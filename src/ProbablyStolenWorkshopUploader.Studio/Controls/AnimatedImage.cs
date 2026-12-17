using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace ProbablyStolenWorkshopUploader.Studio.Controls
{
    /// <summary>
    /// An <see cref="Image"/> that actually plays animated GIFs. WPF's BitmapImage only ever
    /// shows the first frame, which made Steam covers look frozen.
    /// </summary>
    public sealed class AnimatedImage : Image
    {
        public static readonly DependencyProperty SourcePathProperty = DependencyProperty.Register(
            nameof(SourcePath), typeof(string), typeof(AnimatedImage),
            new PropertyMetadata(null, OnSourcePathChanged));

        private readonly DispatcherTimer timer = new DispatcherTimer();
        private List<Frame> frames;
        private int index;
        private string loadedPath;

        private sealed class Frame
        {
            internal BitmapSource Image;
            internal TimeSpan Delay;
        }

        public AnimatedImage()
        {
            Stretch = Stretch.Uniform;
            timer.Tick += OnTick;
        }

        public string SourcePath
        {
            get => (string)GetValue(SourcePathProperty);
            set => SetValue(SourcePathProperty, value);
        }

        private static void OnSourcePathChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) =>
            ((AnimatedImage)d).Load(e.NewValue as string);

        private void Load(string path)
        {
            timer.Stop();
            frames = null;
            index = 0;
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                Source = null;
                loadedPath = null;
                return;
            }
            if (string.Equals(path, loadedPath, StringComparison.OrdinalIgnoreCase)) return;
            loadedPath = path;

            try
            {
                if (!path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase))
                {
                    Source = DecodeStatic(path);
                    return;
                }
                var decoder = new GifBitmapDecoder(new Uri(path, UriKind.Absolute),
                    BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
                if (decoder.Frames.Count <= 1)
                {
                    Source = DecodeStatic(path);
                    return;
                }
                frames = Compose(decoder);
                if (frames.Count <= 1)
                {
                    Source = DecodeStatic(path);
                    return;
                }
                Source = frames[0].Image;
                index = 0;
                timer.Interval = frames[0].Delay;
                timer.Start();
            }
            catch
            {
                // A corrupt or unsupported file must not take the window down.
                try { Source = DecodeStatic(path); } catch { Source = null; }
            }
        }

        private static BitmapSource DecodeStatic(string path)
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.DecodePixelWidth = 720;
            bitmap.UriSource = new Uri(path, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }

        /// <summary>
        /// GIF frames can be stored as partial rectangles with an offset; lay each one onto a
        /// full-size canvas so playback does not jump around.
        /// </summary>
        private static List<Frame> Compose(GifBitmapDecoder decoder)
        {
            var result = new List<Frame>();
            var width = decoder.Frames[0].PixelWidth;
            var height = decoder.Frames[0].PixelHeight;
            var sameSize = true;
            foreach (var frame in decoder.Frames)
            {
                if (frame.PixelWidth != width || frame.PixelHeight != height) { sameSize = false; break; }
            }

            foreach (var frame in decoder.Frames)
            {
                var delay = TimeSpan.FromMilliseconds(100);
                if (frame.Metadata is BitmapMetadata meta)
                {
                    try
                    {
                        if (meta.GetQuery("/grctlext/Delay") is ushort ticks && ticks > 0)
                            delay = TimeSpan.FromMilliseconds(Math.Max(20, ticks * 10));
                    }
                    catch { }
                }

                BitmapSource image = frame;
                if (!sameSize)
                {
                    int left = 0, top = 0;
                    if (frame.Metadata is BitmapMetadata m)
                    {
                        try { if (m.GetQuery("/imgdesc/Left") is ushort l) left = l; } catch { }
                        try { if (m.GetQuery("/imgdesc/Top") is ushort t) top = t; } catch { }
                    }
                    var visual = new DrawingVisual();
                    using (var dc = visual.RenderOpen())
                    {
                        dc.DrawImage(frame, new Rect(left, top, frame.PixelWidth, frame.PixelHeight));
                    }
                    var target = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
                    target.Render(visual);
                    target.Freeze();
                    image = target;
                }

                result.Add(new Frame { Image = image, Delay = delay });
            }
            return result;
        }

        private void OnTick(object sender, EventArgs e)
        {
            if (frames == null || frames.Count == 0)
            {
                timer.Stop();
                return;
            }
            index = (index + 1) % frames.Count;
            Source = frames[index].Image;
            timer.Interval = frames[index].Delay;
        }
    }
}
