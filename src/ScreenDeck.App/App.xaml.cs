using System.Threading;
using System.Windows;

namespace ScreenDeck.App;
public partial class App : Application
{
#if !LAYOUT_DEMO
    EventWaitHandle? show;
    RegisteredWaitHandle? listener;
#endif
    protected override void OnStartup(StartupEventArgs e)
    {
        if(e.Args is ["--preview-offline"])
        {

            try {new MainWindow().RenderPreview(); Shutdown(0);}
            catch(Exception ex){System.IO.File.WriteAllText("preview-error.txt",ex.ToString());Shutdown(1);}
            return;
        }
#if LAYOUT_DEMO
        var demo=new MainWindow();
        demo.ConfigureDemo();
        MainWindow=demo;
        demo.Show();
#else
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
#endif
    }

    protected override void OnExit(ExitEventArgs e)
    {
#if !LAYOUT_DEMO
        listener?.Unregister(null);
        show?.Dispose();
#endif
        base.OnExit(e);
    }
}

