// PurePic © 2026 Gacob2014. All rights reserved.
using System;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;

[assembly: AssemblyTitle("PurePic")]
[assembly: AssemblyDescription("PurePic - 轻量图片浏览器（只读查看，不修改原图）")]
[assembly: AssemblyProduct("PurePic")]
[assembly: AssemblyCompany("Gacob2014")]
[assembly: AssemblyCopyright("Copyright © 2026 Gacob2014. All rights reserved.")]
[assembly: AssemblyVersion("9.2.0.0")]
[assembly: AssemblyFileVersion("9.2.0.0")]
[assembly: AssemblyInformationalVersion("9.2.0")]

namespace PreviewLite
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            try
            {
                Application app = new Application();
                app.ShutdownMode = ShutdownMode.OnMainWindowClose;
                app.DispatcherUnhandledException += delegate(object s, DispatcherUnhandledExceptionEventArgs e)
                {
                    Diag.Log("UNHANDLED {0}", e.Exception != null ? e.Exception.ToString() : "unknown");
                    e.Handled = true;
                    try
                    {
                        MessageBox.Show("PurePic 遇到了一点问题：\n" + (e.Exception != null ? e.Exception.Message : "未知错误"),
                            "PurePic", MessageBoxButton.OK, MessageBoxImage.Warning);
                    }
                    catch { }
                };
                PreviewWindow win = new PreviewWindow(args);
                return app.Run(win);
            }
            catch (Exception ex)
            {
                Diag.Log("FATAL {0}", ex.ToString());
                try
                {
                    MessageBox.Show("PurePic 启动失败：\n" + ex.Message, "PurePic", MessageBoxButton.OK, MessageBoxImage.Error);
                }
                catch { }
                return 1;
            }
        }
    }
}