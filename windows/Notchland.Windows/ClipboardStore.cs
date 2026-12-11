using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows;
using System.Windows.Media.Imaging;

namespace Notchland;

/// Pano geçmişi: metin, bağlantı, görsel ve dosya.
/// Gizlilik: şifre yöneticilerinin "geçmişe alma" diye işaretlediği kopyalar hiç okunmaz.
sealed class ClipboardStore
{
    public sealed class Item
    {
        public string Kind { get; set; } = "text"; // text, link, image, files
        public string? Text { get; set; }
        public List<string>? Files { get; set; }
        public string? Image { get; set; }
        public DateTime Date { get; set; } = DateTime.Now;
    }

    const int Limit = 60;
    static readonly string ImageDir = Path.Combine(Store.Dir, "Pano");

    public List<Item> Items { get; } = Store.Load("pano.json", new List<Item>());
    public event Action? Changed;

    /// Kendi yaptığımız kopyalama geçmişe yeniden eklenmesin.
    DateTime ignoreUntil;

    public ClipboardStore() => Directory.CreateDirectory(ImageDir);

    /// WM_CLIPBOARDUPDATE geldiğinde çağrılır.
    public void Capture()
    {
        if (DateTime.Now < ignoreUntil) return;
        IDataObject? data = null;
        for (int i = 0; i < 5 && data == null; i++)
        {
            /// Pano başka bir süreçte açıkken kısa süre kilitli olabilir.
            try { data = Clipboard.GetDataObject(); }
            catch { Thread.Sleep(40); }
        }
        if (data == null || IsPrivate(data)) return;

        try
        {
            Item? item = null;
            if (data.GetDataPresent(DataFormats.FileDrop) && data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            {
                item = new Item { Kind = "files", Files = files.ToList() };
            }
            else if (data.GetDataPresent(DataFormats.UnicodeText) && data.GetData(DataFormats.UnicodeText) is string text && !string.IsNullOrWhiteSpace(text))
            {
                bool link = Uri.TryCreate(text.Trim(), UriKind.Absolute, out var uri) && (uri.Scheme == "http" || uri.Scheme == "https");
                item = new Item { Kind = link ? "link" : "text", Text = text };
            }
            else if (data.GetDataPresent(DataFormats.Bitmap) && Clipboard.GetImage() is BitmapSource image)
            {
                var file = Path.Combine(ImageDir, $"{DateTime.Now:yyyyMMdd-HHmmss-fff}.png");
                using (var fs = File.Create(file))
                {
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(image));
                    enc.Save(fs);
                }
                item = new Item { Kind = "image", Image = file };
            }
            if (item == null) return;

            /// Aynı metin tekrar kopyalandıysa yinelemek yerine başa al.
            var same = Items.FirstOrDefault(i => i.Kind == item.Kind && item.Text != null && i.Text == item.Text);
            if (same != null) { same.Date = DateTime.Now; Items.MoveToFront(same); }
            else Items.Insert(0, item);

            while (Items.Count > Limit) Discard(Items[^1]);
            Save();
        }
        catch (Exception ex) { Program.Log(ex); }
    }

    static bool IsPrivate(IDataObject d)
    {
        try
        {
            if (d.GetDataPresent("ExcludeClipboardContentFromMonitorProcessing")) return true;
            if (d.GetDataPresent("Clipboard Viewer Ignore")) return true;
            if (d.GetDataPresent("CanIncludeInClipboardHistory") &&
                d.GetData("CanIncludeInClipboardHistory") is MemoryStream ms && ms.Length >= 4 &&
                BitConverter.ToInt32(ms.ToArray(), 0) == 0) return true;
            return false;
        }
        /// Okuyamadıysak gizli say: yanlışlıkla şifre saklamaktansa bir kopyayı kaçırmak iyidir.
        catch { return true; }
    }

    /// Öğeyi panoya geri koyar (ardından pencere öndeki uygulamaya yapıştırır).
    public bool Restore(Item item)
    {
        var d = new DataObject();
        switch (item.Kind)
        {
            case "files" when item.Files != null:
                var list = new StringCollection();
                list.AddRange(item.Files.ToArray());
                d.SetFileDropList(list);
                break;
            case "image" when item.Image != null && File.Exists(item.Image):
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(item.Image);
                bmp.EndInit();
                d.SetImage(bmp);
                break;
            default:
                d.SetText(item.Text ?? "", TextDataFormat.UnicodeText);
                break;
        }
        ignoreUntil = DateTime.Now.AddMilliseconds(700);
        for (int i = 0; i < 5; i++)
        {
            try
            {
                Clipboard.SetDataObject(d, true);
                item.Date = DateTime.Now;
                Items.MoveToFront(item);
                Save();
                return true;
            }
            catch { Thread.Sleep(40); }
        }
        return false;
    }

    public void Remove(Item item)
    {
        Discard(item);
        Save();
    }

    public void Clear()
    {
        foreach (var i in Items.ToList()) Discard(i);
        Save();
    }

    void Discard(Item item)
    {
        Items.Remove(item);
        if (item.Image != null) try { File.Delete(item.Image); } catch { }
    }

    void Save()
    {
        Store.Save("pano.json", Items);
        Changed?.Invoke();
    }
}
