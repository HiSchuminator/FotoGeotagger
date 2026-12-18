using System.IO;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using Windows.ApplicationModel.DataTransfer;
using Windows.Storage;
using WinRT;

namespace FotoGeotagger;

// Teilen über den Windows-Teilen-Dialog (WhatsApp, Outlook, Teams …).
// Die Fotos werden als verkleinerte Kopien (ohne EXIF/GPS) in einen Temp-Ordner geschrieben; die Originale bleiben unberührt.
public static class ShareHelper
{
    [ComImport, Guid("3A3DCD6C-3EAB-43DC-BCDE-45671CE800C8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDataTransferManagerInterop
    {
        IntPtr GetForWindow(IntPtr appWindow, [In] ref Guid riid);
        void ShowShareUIForWindow(IntPtr appWindow);
    }

    private static readonly Guid DtmIid = new("a5caee9b-8708-49d1-8d36-67d25a8da00c");
    private static string? _tempDir;

    public static string PrepareCopy(string src, int maxSide)
    {
        _tempDir ??= System.IO.Path.Combine(System.IO.Path.GetTempPath(), "FotoGeotagger_Teilen");
        Directory.CreateDirectory(_tempDir);
        if (ImageFormats.IsSidecar(src))
        {
            // Videos, HEIC und RAW kann System.Drawing nicht lesen: Datei unverändert weitergeben.
            string copy = System.IO.Path.Combine(_tempDir, System.IO.Path.GetFileName(src));
            File.Copy(src, copy, true);
            return copy;
        }
        string dest = System.IO.Path.Combine(_tempDir, System.IO.Path.GetFileNameWithoutExtension(src) + ".jpg");
        int n = 1;
        while (File.Exists(dest)) dest = System.IO.Path.Combine(_tempDir, $"{System.IO.Path.GetFileNameWithoutExtension(src)}_{n++}.jpg");

        using var img = System.Drawing.Image.FromFile(src);
        // EXIF-Ausrichtung anwenden (Hochformat-Fotos)
        if (img.PropertyIdList.Contains(0x0112))
        {
            int o = img.GetPropertyItem(0x0112)!.Value![0];
            var rf = o switch { 3 => RotateFlipType.Rotate180FlipNone, 6 => RotateFlipType.Rotate90FlipNone, 8 => RotateFlipType.Rotate270FlipNone, _ => RotateFlipType.RotateNoneFlipNone };
            if (rf != RotateFlipType.RotateNoneFlipNone) img.RotateFlip(rf);
        }
        double scale = Math.Min(1.0, (double)maxSide / Math.Max(img.Width, img.Height));
        int w = Math.Max(1, (int)(img.Width * scale)), h = Math.Max(1, (int)(img.Height * scale));
        using var bmp = new Bitmap(w, h);
        using (var g = Graphics.FromImage(bmp))
        {
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.DrawImage(img, 0, 0, w, h);
        }
        var enc = ImageCodecInfo.GetImageEncoders().First(e => e.FormatID == ImageFormat.Jpeg.Guid);
        using var ep = new EncoderParameters(1);
        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 88L);
        bmp.Save(dest, enc, ep);
        return dest;
    }

    public static async Task ShowAsync(System.Windows.Window owner, IList<string> files, string text)
    {
        var storage = new List<IStorageItem>();
        foreach (var f in files) storage.Add(await StorageFile.GetFileFromPathAsync(f));
        IntPtr hwnd = new WindowInteropHelper(owner).Handle;
        var interop = DataTransferManager.As<IDataTransferManagerInterop>();
        var iid = DtmIid;
        IntPtr abi = interop.GetForWindow(hwnd, ref iid);
        var dtm = MarshalInterface<DataTransferManager>.FromAbi(abi);
        Windows.Foundation.TypedEventHandler<DataTransferManager, DataRequestedEventArgs>? handler = null;
        handler = (s, a) =>
        {
            s.DataRequested -= handler;
            var d = a.Request.Data;
            d.Properties.Title = "Fotos teilen";
            if (!string.IsNullOrWhiteSpace(text)) d.SetText(text);
            d.SetStorageItems(storage);
        };
        dtm.DataRequested += handler;
        interop.ShowShareUIForWindow(hwnd);
    }

    public static void CleanOld()
    {
        try { var d = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "FotoGeotagger_Teilen"); if (Directory.Exists(d)) Directory.Delete(d, true); } catch { }
    }
}
