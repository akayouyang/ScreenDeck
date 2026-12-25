using System.Text;
using System.Text.Json.Nodes;
using ScreenDeck.Sunshine;
using Xunit;

namespace ScreenDeck.Tests;

public class SunshineTests
{
    const string Agent=@"C:\My Apps\ScreenDeck.Agent.exe";
    static byte[] Existing => Encoding.UTF8.GetBytes("""
        { "env":{"X":"中文"}, "apps":[ {"name":"Desktop"}, {"name":"Steam","prep-cmd":[{"do":"original"}]} ],"other":true }
        """);

    [Fact]
    public void InstallIsIdempotentAndUninstallIsByteExact()
    {
        var installed=AppCatalog.Edit(Existing,Agent,"install");
        var apps=JsonNode.Parse(installed)!["apps"]!.AsArray();
        Assert.Equal(3,apps.Count);
        var prep=apps[2]!["prep-cmd"]![0]!;
        Assert.Equal($"\"{Agent}\" sun-do",prep["do"]!.GetValue<string>());
        Assert.Equal($"\"{Agent}\" sun-undo",prep["undo"]!.GetValue<string>());
        Assert.False(prep["elevated"]!.GetValue<bool>());
        Assert.Equal(installed,AppCatalog.Edit(installed,Agent,"install"));
        Assert.Equal(Existing,AppCatalog.Edit(installed,Agent,"uninstall"));
        Assert.Equal(Existing,AppCatalog.Edit(Existing,Agent,"uninstall"));
    }

    [Fact]
    public void RefuseUnownedNameOrChangedItem()
    {
        var colliding=Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(Existing).Replace("Steam",AppCatalog.Name));
        Assert.Throws<IOException>(()=>AppCatalog.Edit(colliding,Agent,"install"));
        Assert.Throws<IOException>(()=>AppCatalog.Edit(colliding,Agent,"repair"));
        var installed=AppCatalog.Edit(Existing,Agent,"install");
        var damaged=Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(installed).Replace("sun-undo","broken"));
        Assert.Throws<IOException>(()=>AppCatalog.Edit(damaged,Agent,"uninstall"));
        Assert.Equal(installed,AppCatalog.Edit(damaged,Agent,"repair"));
    }

    [Fact]
    public void OtherAppsSurviveEditsAndBom()
    {
        byte[] input=[..Encoding.UTF8.Preamble,..Existing];
        var installed=AppCatalog.Edit(input,Agent,"install");
        var edited=Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(installed).Replace("Steam","New"));
        Assert.Equal(Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(input).Replace("Steam","New")),
            AppCatalog.Edit(edited,Agent,"uninstall"));
    }

    [Fact]
    public void StagingDoesNotWriteSourceAndRollbackChecksForDrift()
    {
        var root=Directory.CreateTempSubdirectory();
        try
        {
            var files=new SunshineFiles(root.FullName);
            File.WriteAllBytes(files.Apps,Existing);
            File.WriteAllText(files.Config,$"output_name = {Guid.NewGuid():B}");
            Assert.NotEqual(Guid.Empty,files.Output());
            var stage=Path.Combine(files.Root,"install");
            CatalogChange.Stage(files,Agent,"install",stage);
            Assert.Equal(Existing,File.ReadAllBytes(files.Apps));
            File.Copy(Path.Combine(stage,"apps.next.json"),files.Apps,true);
            var back=Path.Combine(files.Root,"undo");
            CatalogChange.Stage(files,Agent,"rollback",back,stage);
            Assert.Equal(Existing,File.ReadAllBytes(Path.Combine(back,"apps.next.json")));
            File.AppendAllText(files.Apps," ");
            Assert.Throws<IOException>(()=>CatalogChange.Stage(files,Agent,"rollback",back+"2",stage));
        }
        finally {root.Delete(true);}
    }

    [Fact]
    public void ValidatesPrepInput()
    {
        var input=new Dictionary<string,string> {["SUNSHINE_CLIENT_WIDTH"]="2064",["SUNSHINE_CLIENT_HEIGHT"]="3096",
            ["SUNSHINE_CLIENT_FPS"]="144",["SUNSHINE_CLIENT_HDR"]="false"};
        Assert.Equal(new ClientRequest(2064,3096,144,false),ClientRequest.Read(k=>input[k]));
        input["SUNSHINE_CLIENT_FPS"]="0";
        Assert.Throws<InvalidDataException>(()=>ClientRequest.Read(k=>input[k]));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"env\":{},\"apps\":[],\"apps\":[]}")]
    [InlineData("{\"env\":{},\"apps\":null}")]
    public void InvalidCatalogFailsClosed(string bad) =>
        Assert.ThrowsAny<System.Text.Json.JsonException>(()=>AppCatalog.Edit(Encoding.UTF8.GetBytes(bad),Agent,"install"));
}
