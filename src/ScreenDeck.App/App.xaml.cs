using System.Threading;
using System.Windows;

namespace ScreenDeck.App;
public partial class App : Application
{
    EventWaitHandle? show;
    RegisteredWaitHandle? listener;
    protected override void OnStartup(StartupEventArgs e)
    {
        if(e.Args is ["--preview-offline"])
        {

            try {new MainWindow().RenderPreview(); Shutdown(0);}
            catch(Exception ex){System.IO.File.WriteAllText("preview-error.txt",ex.ToString());Shutdown(1);}
            return;
        }
        if(!e.Args.Contains("--check-ui"))
        {
            show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\ScreenDeck.OpenWindow",out bool first);
            if(!first)
            {
                if(!e.Args.Contains("--tray"))show.Set();
                Shutdown();
                return;
            }
            listener=ThreadPool.RegisterWaitForSingleObject(show,(_,_)=>Dispatcher.BeginInvoke(()=>
                (MainWindow as ScreenDeck.App.MainWindow)?.RestoreWindow()),null,Timeout.Infinite,false);
        }
        StartupUri=new Uri("MainWindow.xaml",UriKind.Relative);base.OnStartup(e);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        listener?.Unregister(null);
        show?.Dispose();
        base.OnExit(e);
    }
}

