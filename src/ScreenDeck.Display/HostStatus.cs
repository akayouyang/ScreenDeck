using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScreenDeck.Display;

public sealed record SessionStamp(
    [property:JsonRequired] bool Ready,
    [property:JsonRequired] Guid? Pending,
    [property:JsonRequired] int Present,
    [property:JsonRequired] bool Managed)
{
    public bool CanStop(Guid expected,bool sunshine)=>
        expected!=Guid.Empty && Pending==expected && Managed==sunshine && (sunshine || Ready && Present==1);
}

public sealed record HostStatus(
    [property:JsonRequired] int Version,
    [property:JsonRequired] SessionStamp Session,
    [property:JsonRequired] MonitorPath[] Screens)
{
    public static HostStatus Read(string json)
    {
        try{
            var value=JsonSerializer.Deserialize<HostStatus>(json);
            if(value==null)throw new InvalidDataException("缺少主机状态。");
            return value.Checked();
        }catch(JsonException e){throw new InvalidDataException("无法识别 Agent 状态，请核对安装版本。",e);}
    }

    public HostStatus Checked()
    {
        if(Version!=1 || Session==null || Screens==null || Screens.Length==0 ||
           Session.Present<0 || Session.Pending==Guid.Empty || Session.Managed && Session.Pending==null ||
           Screens.Any(s=>s==null || string.IsNullOrEmpty(s.Path) || s.Name==null ||
              string.IsNullOrEmpty(s.Source) || s.Width==0 || s.Height==0) ||
           Screens.Select(s=>s.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count()!=Screens.Length)
            throw new InvalidDataException("Agent 返回的显示状态不完整。");
        if(Session.Ready && (Session.Pending==null || Session.Present!=1 ||
            Screens.Count(s=>s.Parsec)!=1 || Screens.Where(s=>!s.Parsec).Any(s=>
                s.Source.Equals(Screens.Single(p=>p.Parsec).Source,StringComparison.OrdinalIgnoreCase))))
            throw new InvalidDataException("当前虚拟屏尚未独立就绪。");
        if(Session.Present==0 && Screens.Any(s=>s.Parsec))
            throw new InvalidDataException("显示路径与设备计数不一致。");
        return this;
    }

    public static async Task<HostStatus> Sample(Func<SessionStamp> stamp,Func<MonitorPath[]> paths,
        int interval=120)
    {
        // Do not join a previous transaction's flags to the next desktop.
        for(int i=0;i<4;i++){
            try{
                var before=stamp();
                var displays=paths();
                if(before==stamp())return new HostStatus(1,before,displays).Checked();
            }catch(Exception e) when(i<3 && e is (FileNotFoundException or InvalidDataException or System.ComponentModel.Win32Exception)){}
            if(i<3)await Task.Delay(interval);
        }
        throw new IOException("会话正在变化，请稍后刷新。");
    }
}
