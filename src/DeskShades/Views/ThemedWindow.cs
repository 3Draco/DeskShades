using DeskShades.Services;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace DeskShades.Views
{
    /// <summary>
    /// Basis für die Bedienfenster (Control Center, Shade-Dialog, Meldungen). Rahmen und Titelleiste
    /// kommen aus dem Design (Style "DsWindow", normale Windows-Titelleiste).
    /// </summary>
    public class ThemedWindow : Window
    {
        public ThemedWindow()
        {
            SetResourceReference(StyleProperty, "DsWindow");
        }

        protected override void OnSourceInitialized(EventArgs e)
        {
            base.OnSourceInitialized(e);
            if (ThemeService.UsesDarkTitleBar)
            {
                // Windows-Titelleiste passend zum dunklen Design (ab Windows 10 20H1)
                int enabled = 1;
                DwmSetWindowAttribute(new WindowInteropHelper(this).Handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref enabled, sizeof(int));
            }
        }

        private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20;

        [DllImport("dwmapi.dll")]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    }

    /// <summary>
    /// Kleiner modaler Dialog: feste Größe, nicht in der Taskleiste, mittig über dem Besitzer.
    /// </summary>
    public class ThemedDialog : ThemedWindow
    {
        public ThemedDialog()
        {
            ResizeMode = ResizeMode.NoResize;
            ShowInTaskbar = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner;
            Padding = new Thickness(18, 16, 18, 16);
        }
    }
}
