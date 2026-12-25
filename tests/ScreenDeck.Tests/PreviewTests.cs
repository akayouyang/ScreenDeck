using System.Text;
using ScreenDeck.Sunshine;
using Xunit;

namespace ScreenDeck.Tests;

public sealed class PreviewTests : IDisposable
{
    readonly DirectoryInfo temp=Directory.CreateTempSubdirectory("ScreenDeckPreview");
    readonly SunshineFiles files;
    readonly string agent,backups;
    readonly byte[] original=Encoding.UTF8.GetBytes("""{"env":{},"apps":[{"name":"Desktop"},{"name":"Steam"}]}""");
    public PreviewTests()
    {
        files=new(temp.FullName);
        agent=Path.Combine(temp.FullName,"runtime-m2-session","ScreenDeck.Agent.exe");
        backups=Path.Combine(temp.FullName,"backups");
        File.WriteAllBytes(files.Apps,original);
        File.WriteAllText(files.Config,$"output_name = {Guid.NewGuid():B}");
    }
    public void Dispose()=>temp.Delete(true);

    CatalogPreview Stage(string action,string? restore=null)
    {
        var path=Path.Combine(backups,Guid.NewGuid().ToString("N"));
        return new(path,CatalogChange.Stage(files,agent,action,path,restore));
    }
    void CommitCopy(CatalogPreview plan)
    {
        plan.Validate(files,agent);
        File.Copy(Path.Combine(plan.DirectoryPath,"apps.next.json"),files.Apps,true);
    }

    [Fact]
    public void OnlyMatchingNonEmptyBackupsAreOffered()
    {
        var install=Stage("install");
        Assert.Empty(CatalogPreview.Backups(files,backups));
        CommitCopy(install);
        Assert.False(Stage("repair").Changed);
        Assert.Equal(install.DirectoryPath,Assert.Single(CatalogPreview.Backups(files,backups)));
        var rollback=Stage("rollback",install.DirectoryPath);
        CommitCopy(rollback);
        Assert.Equal(original,File.ReadAllBytes(files.Apps));
        CommitCopy(Stage("rollback",rollback.DirectoryPath));
        CommitCopy(Stage("uninstall"));
        Assert.Equal(original,File.ReadAllBytes(files.Apps));
    }

    [Theory]
    [InlineData("apps.next.json")]
    [InlineData("apps.original.json")]
    [InlineData("sunshine.conf")]
    [InlineData("live")]
    [InlineData("config")]
    public void DriftAfterPreviewBlocksApply(string target)
    {
        var plan=Stage("install");
        File.AppendAllText(target switch{"live"=>files.Apps,"config"=>files.Config,_=>Path.Combine(plan.DirectoryPath,target)}," ");
        Assert.Throws<IOException>(()=>plan.Validate(files,agent));
    }

    [Theory]
    [InlineData("Steam","Other")]
    [InlineData("sun-session","unverified")]
    public void EvenMatchingDigestsCannotRestoreOtherAppsOrForeignCommands(string from,string to)
    {
        var plan=Stage("install");
        var path=Path.Combine(plan.DirectoryPath,"apps.next.json");
        File.WriteAllText(path,File.ReadAllText(path).Replace(from,to));
        var modified=plan with{Change=plan.Change with{Operation="rollback",After=CatalogChange.Hash(File.ReadAllBytes(path))}};
        Assert.Throws<IOException>(()=>modified.Validate(files,agent));
        Assert.Equal(original,File.ReadAllBytes(files.Apps));
    }
}
