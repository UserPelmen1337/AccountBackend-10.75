using AccountBackend;
using Newtonsoft.Json.Linq;
using static AccountBackend.J;

var data=Path.GetFullPath(args[0]);
if(args.Length>1 && args[1]=="--differential") {
    string? line; while((line=Console.ReadLine())!=null) {
        var input=Parse(line); Clock=new FixedClock(input.D("time"));
        using var db=new Store(input.S("database"),10000000,10000,data);
        try {
            JToken result=input.S("operation") switch {
                "commerce"=>new Commerce(db).Purchase(input.I("user"),input.S("key"),(JObject)input["request"]!),
                "mission"=>new Missions(db).Process(input.I("user"),input.S("route"),input.S("key"),(JObject)input["request"]!),
                _=>throw new Exception("Unknown differential operation")
            };
            Console.WriteLine(Dump(new JObject { ["result"]=result,["state"]=Snapshot(db) }));
        } catch(RequestError e) { Console.WriteLine(Dump(new JObject { ["error"]=e.Message,["state"]=Snapshot(db) })); }
    }
    return;
}
using(var db=new Store(":memory:",10000000,10000,data)) {
    db.LoadCatalog(data); var router=new Router(db); uint index=0;
    Reply Call(string route,JObject value)=>router.Dispatch(route,"json",Dump(value),++index);
    var connect=(JObject)Call("/main/open_connect/",new JObject { ["hand_shake"]=Guid.NewGuid().ToString() }).Body!;
    var account=(JObject)Call("/main/register/",new JObject { ["connect_id"]=connect["connect_id"],["reg_token"]="FKDJfjLSdhHfKJDS",["vProtocol"]=2 }).Body!;
    var login=(JObject)Call("/main/login/",new JObject { ["connect_id"]=connect["connect_id"],["token"]=account["token"] }).Body!;
    var token=login.S("session_token"); var auth=new JObject { ["session_token"]=token };
    Check(Call("/user/get_cloud_data/",auth).Body!["User"]!.S("nik")=="user 1","account default nickname");
    Check(Call("/user/get_cloud_data/",new JObject { ["session_token"]="fake" }).Code==401,"unauthorized rejected");
    var buy=new JObject { ["session_token"]=token,["version"]=1,["items"]=new JArray(new JObject { ["strID"]="Golf" }) };
    var first=router.Dispatch("/sell/buy_items/","json",Dump(buy),100); var retry=router.Dispatch("/sell/buy_items/","json",Dump(buy),100);
    Check(first.Code==0 && Same(first.Body,retry.Body) && db.Account(1).I("diamonds")==9970,"atomic purchase and replay");
    var mp=new JObject { ["session_token"]=token,["user_id"]=1 }; Check(((JArray)Call("/match/list/",mp).Body!["items"]!).Count==0,"multiplayer list empty"); Check(Call("/match/try_connect_to_game_server/",mp).Code==503,"multiplayer connect refused");
    Check(Call("/game/validate_session/",auth).Code==503,"android game server admission disabled");
    var bytes=Transport.Response(7,new Reply(0,"",new JValue("ok_begin"))); using var reader=new BinaryReader(new MemoryStream(bytes)); Check(reader.ReadInt16()==15777 && reader.ReadUInt32()==7 && reader.ReadInt16()==0,"binary response header");
    try { new UnimplementedGamePacketBridge().MirrorToUnet(new(0,ReadOnlyMemory<byte>.Empty)); throw new Exception("bridge unexpectedly implemented"); } catch(NotSupportedException) { Console.WriteLine("PASS bridge stub explicit failure"); }

    var promoLog=Call("/promo/activate_code/",new JObject { ["session_token"]=token,["code"]=" example 1 " }); var coinsBefore=db.Account(1).I("coins"); 
    Check(promoLog.Code==0 && promoLog.Body!.Bool("ok") && promoLog.Body["add_coins"]!.Value<long>()==1000000 && promoLog.Body["add_diamonds"]!.Value<long>()==500 && promoLog.Body.S("result_txt").Contains("1 000 000"),"promo grants coins and diamonds");
    Check(db.Account(1).I("coins")==10000000+1000000 && db.Account(1).I("diamonds")==9970+500 && Call("/user/get_cloud_data/",auth).Body!["User"]!.I("coins")==coinsBefore,"promo balance in profile");
    var again=Call("/promo/activate_code/",new JObject { ["session_token"]=token,["code"]="EXAMPLE1" }); Check(again.Code==0 && !again.Body!.Bool("ok") && db.Account(1).I("coins")==coinsBefore,"promo cannot be reused");
    var wrong=Call("/promo/activate_code/",new JObject { ["session_token"]=token,["code"]="NOPE" }); Check(wrong.Code==0 && !wrong.Body!.Bool("ok") && wrong.Body.S("result_txt")!="","promo invalid code message");
    Check(Call("/promo/activate_code/",new JObject { ["code"]="EXAMPLE1" }).Code==401,"promo requires session");
}
var temp=Path.Combine(Path.GetTempPath(),"ab1075-"+Guid.NewGuid().ToString("N")); CopyDirectory(data,temp);
try {
    File.WriteAllText(Path.Combine(temp,"promocodes.json"),Dump(new JObject { ["codes"]=new JArray(
        new JObject { ["code"]="Big",["coins"]=(long)int.MaxValue,["diamonds"]=(long)int.MaxValue },
        new JObject { ["code"]="ONE",["diamonds"]=7,["max_uses"]=1,["message"]="gift {diamonds}" },
        new JObject { ["code"]="OLD",["coins"]=5,["expires"]="2020-01-01T00:00:00Z" },
        new JObject { ["code"]="OFF",["coins"]=5,["enabled"]=false }) }));
    var missionsFile=Parse(File.ReadAllText(Path.Combine(temp,"missions.json"))); missionsFile["defaults"]=new JObject { ["coins"]=123,["diamonds"]=45 };
    ((JArray)missionsFile["missions"]!).Add(new JObject { ["name"]="Custom Both",["id"]=9000,["coins"]=777,["diamonds"]=33,["mode"]="fixed" }); File.WriteAllText(Path.Combine(temp,"missions.json"),Dump(missionsFile));
    using var db2=new Store(":memory:",100,200,temp); db2.Options=Parse("{\"accept_unknown_missions\":true,\"enforce_mission_order\":false}"); db2.LoadCatalog(temp); var r2=new Router(db2); uint n=0;
    Reply Call2(string route,JObject value)=>r2.Dispatch(route,"json",Dump(value),++n);
    JObject Login2() { var c=(JObject)Call2("/main/open_connect/",new JObject { ["hand_shake"]=Guid.NewGuid().ToString() }).Body!; var a=(JObject)Call2("/main/register/",new JObject { ["connect_id"]=c["connect_id"],["reg_token"]="FKDJfjLSdhHfKJDS",["vProtocol"]=2 }).Body!; return new JObject { ["session_token"]=((JObject)Call2("/main/login/",new JObject { ["connect_id"]=c["connect_id"],["token"]=a["token"] }).Body!).S("session_token") }; }
    var u1=Login2(); var u2=Login2(); var u3=Login2();
    Check(Call2("/promo/activate_code/",new JObject(u3) { ["code"]="big" }).Body!.Bool("ok") && db2.Account(3).I("coins")==int.MaxValue && db2.Account(3).I("diamonds")==int.MaxValue,"promo clamps to balance limit");
    Check(Call2("/promo/activate_code/",new JObject(u1) { ["code"]="ONE" }).Body!.S("result_txt")=="gift 7","promo custom message");
    Check(!Call2("/promo/activate_code/",new JObject(u2) { ["code"]="ONE" }).Body!.Bool("ok") && db2.Account(2).I("diamonds")==200,"promo max_uses enforced");
    Check(!Call2("/promo/activate_code/",new JObject(u2) { ["code"]="OLD" }).Body!.Bool("ok") && !Call2("/promo/activate_code/",new JObject(u2) { ["code"]="OFF" }).Body!.Bool("ok") && db2.Account(2).I("coins")==100,"promo expired and disabled codes rejected");
    File.WriteAllText(Path.Combine(temp,"promocodes.json"),Dump(new JObject { ["codes"]=new JArray(new JObject { ["code"]="LIVE",["coins"]=11,["diamonds"]=22 }) }));
    Check(Call2("/promo/activate_code/",new JObject(u2) { ["code"]="live" }).Body!.Bool("ok") && db2.Account(2).I("coins")==111 && db2.Account(2).I("diamonds")==222,"promo file reloads without restart");
    for(int i=0;i<12;i++) Call2("/promo/activate_code/",new JObject(u2) { ["code"]="bad"+i });
    Check(!Call2("/promo/activate_code/",new JObject(u2) { ["code"]="LIVE" }).Body!.Bool("ok"),"promo brute force throttled");
    JObject Play(JObject user,string mission,bool win=true) {
        Call2("/Mis/start/",new JObject(user) { ["mission_str_id"]=mission }); db2.Exec("UPDATE mission_runs SET started_at=? WHERE status='active'",J.Time-12);
        return (JObject)Call2("/Mis/complete/",new JObject(user) { ["mission_str_id"]=mission,["is_win"]=win,["spend_time_sec"]=10.5 }).Body!;
    }
    var both=Play(u2,"Custom Both"); Check(both["add_coins"]!.Value<long>()==777 && both["add_diamonds"]!.Value<long>()==33 && both.Bool("reward_first_time") && db2.Account(2).I("coins")==111+777 && db2.Account(2).I("diamonds")==222+33,"mission pays custom coins and diamonds");
    var repeat=Play(u2,"Custom Both"); Check(repeat["add_coins"]!.Value<long>()==777 && !repeat.Bool("reward_first_time"),"mission repeat is not first time");
    var unknown=Play(u2,"Mission From 10.75"); Check(unknown["add_coins"]!.Value<long>()==123 && unknown["add_diamonds"]!.Value<long>()==45,"unknown mission uses defaults");
    var lost=Play(u2,"Custom Both",false); Check(lost["add_coins"]!.Value<long>()==0 && !lost.Bool("is_win"),"lost mission pays nothing");
    Check(Play(u2,"Get Drugs")["add_diamonds"]!.Value<long>()==250,"legacy currency/reward missions still work");
    Check(Call2("/user/set_new_langs/",u2).Code==0 && Call2("/user/inventory_increase_minus/",u2).Code==0,"auxiliary 10.75 routes acknowledged");
} finally { Directory.Delete(temp,true); }
{ using var db=new Store(":memory:",10000000,10000,data); db.LoadCatalog(data);
    Check(db.Query("PRAGMA integrity_check")[0].Properties().First().Value.ToString()=="ok","sqlite integrity");
}
Console.WriteLine("ALL TESTS PASS");
static void Check(bool value,string name) { if(!value) throw new Exception(name); Console.WriteLine("PASS "+name); }
static void CopyDirectory(string from,string to) { Directory.CreateDirectory(to); foreach(var file in Directory.GetFiles(from)) File.Copy(file,Path.Combine(to,Path.GetFileName(file))); foreach(var dir in Directory.GetDirectories(from)) CopyDirectory(dir,Path.Combine(to,Path.GetFileName(dir))); }
static JObject Snapshot(Store db) => new() { ["accounts"]=new JArray(db.Query("SELECT id,nickname,coins,diamonds,revision FROM accounts ORDER BY id")),["inventory"]=new JArray(db.Query("SELECT * FROM inventory ORDER BY account_id,str_id")),["profiles"]=new JArray(db.Query("SELECT * FROM saved_profiles ORDER BY account_id,block,item_key")),["progress"]=new JArray(db.Query("SELECT * FROM mission_progress ORDER BY account_id,mission_name")) };
sealed class FixedClock(double seconds) : TimeProvider { public override DateTimeOffset GetUtcNow()=>DateTimeOffset.FromUnixTimeMilliseconds((long)(seconds*1000)); }
