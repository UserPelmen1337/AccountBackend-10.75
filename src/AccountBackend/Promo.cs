using Newtonsoft.Json.Linq;
using System.Globalization;
using static AccountBackend.J;

namespace AccountBackend;

// Промокоды: data/promocodes.json перечитывается при каждой активации, поэтому коды можно менять без перезапуска сервера.
public sealed class Promo(Store db)
{
    static readonly Dictionary<string,string> DefaultMessages=new() {
        ["success"]="Промокод активирован! Получено: {rewards}",
        ["invalid"]="Промокод не найден",
        ["used"]="Вы уже активировали этот промокод",
        ["expired"]="Срок действия промокода истёк",
        ["limit"]="Промокод больше недоступен",
        ["throttled"]="Слишком много попыток, подождите минуту",
    };
    readonly Dictionary<long,Queue<double>> failures=new();
    public static string Normalize(string code)=>new string(code.Where(c=>!char.IsWhiteSpace(c)).ToArray()).ToUpperInvariant();
    string Message(JObject file,string key,string? custom=null) {
        if(!string.IsNullOrEmpty(custom)) return custom;
        var configured=file["messages"]?[key];
        return configured?.Type==JTokenType.String ? (string)configured! : DefaultMessages[key];
    }
    static string Rewards(long coins,long diamonds) {
        var parts=new List<string>(); if(coins>0) parts.Add(coins.ToString("N0",CultureInfo.InvariantCulture).Replace(","," ")+" монет"); if(diamonds>0) parts.Add(diamonds.ToString("N0",CultureInfo.InvariantCulture).Replace(","," ")+" алмазов");
        return parts.Count==0 ? "—" : string.Join(", ",parts);
    }
    static bool TryExpiry(JToken? value,out DateTimeOffset result) {
        result=default; if(value is not JValue { Value: not null } v) return false;
        if(v.Value is DateTime date) { result=new DateTimeOffset(date.Kind==DateTimeKind.Unspecified?DateTime.SpecifyKind(date,DateTimeKind.Utc):date.ToUniversalTime()); return true; }
        if(v.Value is DateTimeOffset offset) { result=offset; return true; }
        return DateTimeOffset.TryParse(v.Value.ToString(),CultureInfo.InvariantCulture,DateTimeStyles.AssumeUniversal,out result);
    }
    public JObject Activate(long account,string rawCode) => db.Atomic(()=> {
        JObject Result(bool ok,string text,long coins=0,long diamonds=0)=>new() { ["result_txt"]=text,["ok"]=ok,["add_coins"]=coins,["add_diamonds"]=diamonds };
        var path=Path.Combine(db.DataDirectory,"promocodes.json"); var file=File.Exists(path) ? Parse(File.ReadAllText(path)) : new JObject { ["codes"]=new JArray() };
        var now=Time; var attempts=failures.TryGetValue(account,out var queue) ? queue : failures[account]=new();
        while(attempts.Count>0 && now-attempts.Peek()>60) attempts.Dequeue();
        if(attempts.Count>=10) return Result(false,Message(file,"throttled"));
        var code=Normalize(rawCode); if(code.Length is 0 or >64) { attempts.Enqueue(now); return Result(false,Message(file,"invalid")); }
        var entry=((file["codes"] as JArray)?.OfType<JObject>() ?? Enumerable.Empty<JObject>()).FirstOrDefault(x=>Normalize(x.S("code"))==code && (x["enabled"]?.Type!=JTokenType.Boolean || x.Bool("enabled")));
        if(entry==null) { attempts.Enqueue(now); return Result(false,Message(file,"invalid")); }
        var coins=entry.I("coins"); var diamonds=entry.I("diamonds");
        Need(coins is >=0 and <=int.MaxValue && diamonds is >=0 and <=int.MaxValue,"invalid_promo_reward");
        if(TryExpiry(entry["expires"],out var expires) && DateTimeOffset.FromUnixTimeSeconds((long)now)>expires) return Result(false,Message(file,"expired"));
        if(db.One("SELECT 1 FROM promo_redemptions WHERE account_id=? AND code=?",account,code)!=null) return Result(false,Message(file,"used"));
        var limit=entry.I("max_uses"); if(limit>0 && db.One("SELECT COUNT(*) AS n FROM promo_redemptions WHERE code=?",code)!.I("n")>=limit) return Result(false,Message(file,"limit"));
        var balance=db.Account(account); coins=Math.Min(coins,int.MaxValue-balance.I("coins")); diamonds=Math.Min(diamonds,int.MaxValue-balance.I("diamonds"));
        db.Exec("UPDATE accounts SET coins=coins+?,diamonds=diamonds+?,revision=revision+1 WHERE id=?",coins,diamonds,account);
        db.Exec("INSERT INTO promo_redemptions VALUES(?,?,?,?,?)",account,code,coins,diamonds,(long)now);
        var custom=entry.S("message"); return Result(true,Message(file,"success",custom==""?null:custom).Replace("{rewards}",Rewards(coins,diamonds)).Replace("{coins}",coins.ToString(CultureInfo.InvariantCulture)).Replace("{diamonds}",diamonds.ToString(CultureInfo.InvariantCulture)),coins,diamonds);
    });
}
