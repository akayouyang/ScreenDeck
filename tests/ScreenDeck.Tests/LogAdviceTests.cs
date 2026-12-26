using ScreenDeck.Core;
using Xunit;

namespace ScreenDeck.Tests;
public class LogAdviceTests
{
    [Fact]
    public void ExistingSessionRequiresLeavingDesktopBeforeRelease()
    {
        var advice=LogAdvice.Explain("System.IO.IOException: A pre-existing session cannot be taken over");
        Assert.Contains("退出 Desktop",advice);
        Assert.Contains("释放手动虚拟屏",advice);
        Assert.Contains("待恢复布局",advice);
    }
    [Fact]
    public void RouteRejectionExplainsOrientationAndRefresh()
    {
        var advice=LogAdvice.Explain("No independent route accepted by Windows");
        Assert.Contains("横竖屏",advice);
        Assert.Contains("刷新率",advice);
    }
    [Fact]
    public void MostRecentRecognizedEventWins()
    {
        Assert.Contains("心跳",LogAdvice.Explain("Display state not confirmed\r\nVDD update failed\n"));
        Assert.Contains("0xC000013A",LogAdvice.Explain("App exited with code [-1073741510]"));
        Assert.Contains("未匹配",LogAdvice.Explain("App exited with code [0]"));
    }
}
