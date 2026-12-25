using ScreenDeck.Core;
using Xunit;

namespace ScreenDeck.Tests;
public class LogAdviceTests
{
    [Fact]
    public void MostRecentRecognizedEventWins()
    {
        Assert.Contains("心跳",LogAdvice.Explain("Display state not confirmed\r\nVDD update failed\n"));
        Assert.Contains("0xC000013A",LogAdvice.Explain("App exited with code [-1073741510]"));
        Assert.Contains("未匹配",LogAdvice.Explain("App exited with code [0]"));
    }
}
