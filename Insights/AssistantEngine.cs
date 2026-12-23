using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace League.Insights;

public sealed record AnalysisSettings(bool Local = false, string Model = "deepseek-flash", int Port = 1234,
    decimal InputPrice = 0, decimal OutputPrice = 0,decimal Budget=0)
{
    internal Uri Endpoint => Local ? new($"http://127.0.0.1:{Port}/v1/chat/completions") :
        new("https://api.deepseek.com/chat/completions");

    internal bool Valid => Model != null && Regex.IsMatch(Model,@"\A[A-Za-z0-9_.:/-]{1,120}\z") &&
        Port is >= 1 and <= 65535 && InputPrice is >= 0 and <= 100000 && OutputPrice is >= 0 and <= 100000 && Budget is >=0 and <=100000;

    internal bool Allows(AnalysisUsage prior,int bytes)=>Valid && (Local || Budget==0 ||
        InputPrice>0 && OutputPrice>0 && prior.Cost+((bytes+256m)*InputPrice+512m*OutputPrice)/1000000m<=Budget);

    internal string Preview(CoachGroup group)
    {
        if (!Valid) throw new InvalidDataException();
        var body=JObject.Parse(Coach.Request(group));
        body["model"]=Model;
        body["max_tokens"]=512;
        var instruction=body.SelectToken("messages[0].content")!;
        instruction.Replace(instruction.ToString()+" 还可设置 tool，取值仅为 losses（筛选值得回看的失利）、lane（对线对照）、trend（变化）、phases（本地死亡时段）、training（计划执行情况）。本机会在当前样本执行，不生成对局编号或额外文字。");
        return body.ToString(Formatting.Indented);
    }
}

internal sealed record AnalysisUsage(long Input=0,long Output=0,decimal Cost=0,int Unpriced=0)
{
    public override string ToString() => $"输入 {Input:N0}  ·  输出 {Output:N0} tokens  ·  已计价约 ¥{Cost:0.####}" +
        (Unpriced==0 ? "" : $"  ·  {Unpriced} 次未计价");
}

internal static class AssistantEngine
{
    private static readonly HttpClient Local = Create(false), Remote = Create(true);
    private static HttpClient Create(bool proxy) => new(new HttpClientHandler
        { AllowAutoRedirect=false,UseCookies=false,UseProxy=proxy })
        { Timeout=TimeSpan.FromSeconds(60),MaxResponseContentBufferSize=1024*1024 };

    internal static async Task<(string Content,AnalysisUsage Total)> Send(AnalysisSettings settings,
        CoachGroup group,string? key,AnalysisUsage prior,CancellationToken token,HttpClient? transport=null)
    {
        string body=settings.Preview(group);
        token.ThrowIfCancellationRequested();
        if(!settings.Allows(prior,Encoding.UTF8.GetByteCount(body))) throw new InvalidOperationException("已达战绩助手预算");
        using var request=new HttpRequestMessage(HttpMethod.Post,settings.Endpoint)
            { Content=new StringContent(body,Encoding.UTF8,"application/json") };
        if (!settings.Local)
        {
            if (string.IsNullOrWhiteSpace(key)) throw new InvalidOperationException();
            request.Headers.Authorization=new("Bearer",key.Trim());
        }
        var http=transport ?? (settings.Local ? Local : Remote);
        using var response=await http.SendAsync(request,token).ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var reply=JObject.Parse(await response.Content.ReadAsStringAsync(token).ConfigureAwait(false));
        static long? Tokens(JToken? value) => value?.Type==JTokenType.Integer && long.TryParse(value.ToString(),out var n)
            && n is >=0 and <=100000000 ? n : null;
        var input=Tokens(reply["usage"]?["prompt_tokens"]);
        var output=Tokens(reply["usage"]?["completion_tokens"]);
        var cost=input * settings.InputPrice + output * settings.OutputPrice;
        if (settings.InputPrice==0 && settings.OutputPrice==0) cost=null;
        if(settings.Budget>0 && !settings.Local && cost==null)
            throw new InvalidDataException("服务未返回可核对的用量。");
        var total=new AnalysisUsage(checked(prior.Input+(input??0)),checked(prior.Output+(output??0)),
            prior.Cost+(cost??0)/1000000,prior.Unpriced+(cost==null ? 1 : 0));
        return (reply.SelectToken("choices[0].message.content")?.Value<string>() ?? "",total);
    }
}
