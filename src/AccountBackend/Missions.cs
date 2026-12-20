using Newtonsoft.Json.Linq;
using System.Text;
using static AccountBackend.J;

namespace AccountBackend;

public sealed class Missions(Store db)
{
    public JToken Process(long id,string route,string key,JObject request) => db.Atomic<JToken>(()=> {
        var payload=(JObject)request.DeepClone(); payload.Remove("session_token"); Need(!payload.Descendants().Any(x=>x.Type==JTokenType.Float && !Number(x)),"invalid_mission_data"); var encoded=Canon(payload); Need(Encoding.UTF8.GetByteCount(encoded)<=32768,"mission_data_too_large"); var digest=Hash(encoded); var now=Time;
        var previous=db.One("SELECT * FROM mission_requests WHERE account_id=? AND route=? AND request_key=?",id,route,key);
        if(previous!=null) { Need(previous.S("fingerprint")==digest,"mission_request_conflict"); return JToken.Parse(previous.S("response_json")); }
        var name=request.S("mission_str_id"); Need(name.Length is >0 and <=128,"invalid_mission_name"); var mission=db.One("SELECT * FROM mission_catalog WHERE name=?",name);
        if(mission==null) { var matches=db.Query("SELECT * FROM mission_catalog WHERE TRIM(name)=?",name.Trim()); if(matches.Count==1) mission=matches[0]; else { Need(matches.Count==0 && Option("accept_unknown_missions",true),"mission_not_found"); mission=Unknown(name); } }
        name=mission.S("name"); JObject result;
        var active=db.One("SELECT * FROM mission_runs WHERE account_id=? AND status='active' ORDER BY id DESC LIMIT 1",id);
        if(route=="/Mis/start/") {
            var before=mission.S("previous_name"); Need(before=="" || !Option("enforce_mission_order",false) || db.One("SELECT 1 FROM mission_progress WHERE account_id=? AND mission_name=?",id,before)!=null,"previous_mission_not_completed");
            string token;
            if(active!=null && active.S("mission_name")==name && now-active.D("started_at")<=30) token=active.S("run_token");
            else { db.Exec("UPDATE mission_runs SET status='abandoned',finished_at=? WHERE account_id=? AND status='active'",now,id); token=Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(24)).ToLowerInvariant(); db.Exec("INSERT INTO mission_runs(account_id,mission_name,run_token,started_at,status) VALUES(?,?,?,?,'active')",id,name,token,now); }
            result=new JObject { ["ok_begin"]=true,["run_id"]=token,["reward_currency"]=mission.S("currency"),["reward"]=mission.I("reward"),["reward_coins"]=mission.I("reward_coins"),["reward_diamonds"]=mission.I("reward_diamonds") };
        } else {
            Need(request["is_win"]?.Type==JTokenType.Boolean && Number(request["spend_time_sec"]) && request.D("spend_time_sec") is >=0 and <=21600,"invalid_mission_result");
            Need(Nil(request["type"]) || request["type"]!.Type==JTokenType.String && request.S("type").Length<=64,"invalid_mission_type");
            Need(Nil(request["completeData"]) || request["completeData"] is JObject,"invalid_complete_data"); var details=request["completeData"] as JObject ?? new JObject(); var win=request.Bool("is_win"); var seconds=request.D("spend_time_sec");
            var old=db.One("SELECT receipt_json FROM mission_runs WHERE account_id=? AND mission_name=? AND finish_fingerprint=? AND receipt_json IS NOT NULL ORDER BY id DESC LIMIT 1",id,name,digest);
            if(old!=null && (active==null || active.S("mission_name")!=name)) result=Parse(old.S("receipt_json"));
            else {
                Need(active!=null && active.S("mission_name")==name,"mission_not_started");
                Need(!request.ContainsKey("run_id") || request.S("run_id")==active!.S("run_token"),"mission_run_mismatch"); var elapsed=now-active!.D("started_at");
                Need(elapsed is >=0 and <=21600 && seconds<=elapsed+30,"invalid_mission_duration"); Need(!win || seconds>=0.1 && elapsed>=1,"mission_completed_too_early"); long coinsReward=0,diamondsReward=0; var firstWin=false;
                if(win) {
                    coinsReward=mission.I("reward_coins"); diamondsReward=mission.I("reward_diamonds"); if(mission.S("mode")=="time") { Need(details["timeElapse"]?.Type==JTokenType.Integer && details.I("timeElapse") is >=1 and <=5,"invalid_race_time_result"); coinsReward=Math.Min(details.I("timeElapse")*1000,mission.I("max_reward")); }
                    if(mission.S("mode")=="race") Need(details["pos"]?.Type==JTokenType.Integer && details.I("pos") is >=0 and <=128,"invalid_race_position");
                    var balance=db.Account(id); coinsReward=Math.Min(coinsReward,int.MaxValue-balance.I("coins")); diamondsReward=Math.Min(diamondsReward,int.MaxValue-balance.I("diamonds")); firstWin=db.One("SELECT 1 FROM mission_progress WHERE account_id=? AND mission_name=?",id,name)==null;
                    db.Exec("UPDATE accounts SET coins=coins+?,diamonds=diamonds+?,revision=revision+1 WHERE id=?",coinsReward,diamondsReward,id);
                    db.Exec("INSERT INTO mission_progress VALUES(?,?,?,?,?,?,?) ON CONFLICT(account_id,mission_name) DO UPDATE SET wins=wins+1,last_win=excluded.last_win,best_seconds=MIN(best_seconds,excluded.best_seconds),last_run=excluded.last_run",id,name,1,(long)now,(long)now,seconds,active.I("id"));
                }
                result=new JObject { ["result"]=true,["add_coins"]=coinsReward,["add_diamonds"]=diamondsReward,["is_win"]=win,["reward_first_time"]=firstWin };
                db.Exec("UPDATE mission_runs SET status=?,finished_at=?,finish_fingerprint=?,receipt_json=? WHERE id=?",win?"won":"lost",now,digest,Dump(result),active.I("id"));
            }
        }
        db.Exec("INSERT INTO mission_requests VALUES(?,?,?,?,?)",id,route,key,digest,Dump(result)); return result;
    });
    bool Option(string key,bool fallback)=>db.Options[key]?.Type==JTokenType.Boolean ? (bool)db.Options[key]! : fallback;
    JObject Unknown(string name) {
        var defaults=db.Options["mission_defaults"] as JObject ?? new JObject(); var coins=defaults.I("coins",5000); var diamonds=defaults.I("diamonds",0);
        Need(coins is >=0 and <=int.MaxValue && diamonds is >=0 and <=int.MaxValue,"invalid_mission_reward");
        var number=(db.One("SELECT MAX(event_id) AS id FROM mission_catalog")?.I("id") ?? 0)+1;
        db.Exec("INSERT INTO mission_catalog(name,event_id,previous_name,currency,reward,mode,max_reward,reward_coins,reward_diamonds) VALUES(?,?,?,?,?,?,?,?,?)",name,number,null,diamonds>0 && coins==0 ? "diamonds":"coins",diamonds>0 && coins==0 ? diamonds:coins,defaults.S("mode","fixed"),defaults.I("max_reward",5000),coins,diamonds);
        return db.One("SELECT * FROM mission_catalog WHERE name=?",name)!;
    }
    public JObject Progress(long id) {
        var result=new JObject(); foreach(var row in db.Query("SELECT p.*,c.event_id FROM mission_progress p JOIN mission_catalog c ON c.name=p.mission_name WHERE account_id=?",id)) {
            var value=new JObject { ["id"]=row.I("event_id"),["replays"]=row.I("wins")-1,["time_win"]=row.I("first_win"),["db_event_id"]=row.I("last_run") }; result[row.S("mission_name")]=value; result.TryAdd(row.S("mission_name").Trim(),value.DeepClone());
        } return result;
    }
}
