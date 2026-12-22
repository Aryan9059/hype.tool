using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shapes;
using PixelFormat = System.Drawing.Imaging.PixelFormat;
using Rectangle = System.Windows.Shapes.Rectangle;
using Color = System.Windows.Media.Color;

namespace Hype.Tool;

public partial class ColorPickerWindow : Window
{
    private const int Radius = 5;
    private const int GridSize = Radius * 2 + 1;

    private readonly byte[] pixels;
    private readonly System.Drawing.Rectangle screen;
    private readonly int stride;
    private readonly Action<string?> done;
    private readonly SolidColorBrush[] brushes = new SolidColorBrush[GridSize * GridSize];
    private bool finished;

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out NativePoint point);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr after, int x, int y, int cx, int cy, uint flags);

    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    public ColorPickerWindow(System.Drawing.Bitmap snapshot, System.Drawing.Rectangle screen, Action<string?> done)
    {
        InitializeComponent();
        this.screen = screen;
        this.done = done;

        var data = snapshot.LockBits(new System.Drawing.Rectangle(0, 0, snapshot.Width, snapshot.Height),
            ImageLockMode.ReadOnly, PixelFormat.Format32bppArgb);
        stride = data.Stride;
        pixels = new byte[stride * data.Height];
        Marshal.Copy(data.Scan0, pixels, 0, pixels.Length);
        snapshot.UnlockBits(data);

        for (var i = 0; i < brushes.Length; i++)
        {
            brushes[i] = new SolidColorBrush(Colors.Black);
            Cells.Children.Add(new Rectangle { Fill = brushes[i] });
        }
    }

    private void Window_SourceInitialized(object? sender, EventArgs e)
    {
        var handle = new WindowInteropHelper(this).Handle;
        SetWindowPos(handle, new IntPtr(-1), screen.X, screen.Y, screen.Width, screen.Height, 0);
        Dispatcher.BeginInvoke(() => { Activate(); Focus(); UpdateLoupe(); });
    }

    private Color? PixelAt(int x, int y)
    {
        if (x < 0 || y < 0 || x >= screen.Width || y >= screen.Height)
            return null;

        var i = y * stride + x * 4;
        return Color.FromRgb(pixels[i + 2], pixels[i + 1], pixels[i]);
    }

    private void UpdateLoupe()
    {
        if (!GetCursorPos(out var cursor))
            return;

        var cx = cursor.X - screen.X;
        var cy = cursor.Y - screen.Y;
        for (var dy = -Radius; dy <= Radius; dy++)
            for (var dx = -Radius; dx <= Radius; dx++)
                brushes[(dy + Radius) * GridSize + dx + Radius].Color = PixelAt(cx + dx, cy + dy) ?? Colors.Black;

        var center = PixelAt(cx, cy) ?? Colors.Black;
        Swatch.Background = new SolidColorBrush(center);
        HexText.Text = $"#{center.R:X2}{center.G:X2}{center.B:X2}";

        var mouse = Mouse.GetPosition(this);
        Loupe.Measure(new System.Windows.Size(double.PositiveInfinity, double.PositiveInfinity));
        var x = mouse.X + 24;
        var y = mouse.Y + 24;
        if (x + Loupe.DesiredSize.Width > ActualWidth) x = mouse.X - 24 - Loupe.DesiredSize.Width;
        if (y + Loupe.DesiredSize.Height > ActualHeight) y = mouse.Y - 24 - Loupe.DesiredSize.Height;
        Canvas.SetLeft(Loupe, x);
        Canvas.SetTop(Loupe, y);
        Loupe.Visibility = Visibility.Visible;
    }

    private void Finish(string? hex)
    {
        if (finished)
            return;

        finished = true;
        Close();
        done(hex);
    }

    private void Window_MouseMove(object sender, System.Windows.Input.MouseEventArgs e) => UpdateLoupe();

    private void Window_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        UpdateLoupe();
        Finish(HexText.Text);
    }

    private void Window_MouseRightButtonDown(object sender, MouseButtonEventArgs e) => Finish(null);

    private void Window_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
            Finish(null);
    }

    private void Window_Deactivated(object? sender, EventArgs e) => Finish(null);
}
