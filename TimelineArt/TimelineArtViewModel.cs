using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using TimelineArt.Setting;
using YukkuriMovieMaker.Commons;
using YukkuriMovieMaker.Plugin;
using YukkuriMovieMaker.Project;
using YukkuriMovieMaker.Project.Items;
using YukkuriMovieMaker.UndoRedo;

namespace TimelineArt.ViewModel
{
    internal class TimelineArtViewModel : INotifyPropertyChanged, ITimelineToolViewModel
    {
        private Timeline? _timeline;
        private UndoRedoManager? _undoRedoManager;

        private string _statusMessage = "画像を選択して実行を押してください。\n※大量のアイテムが追加されるので注意！";
        public string StatusMessage
        {
            get => _statusMessage;
            set
            {
                _statusMessage = value;
                OnPropertyChanged(nameof(StatusMessage));
            }
        }

        public ICommand ExecuteCommand { get; }

        public TimelineArtViewModel()
        {
            ExecuteCommand = new ActionCommand(
                _ => CanExecute(),
                async _ => await ExecuteAsync()
            );

            TimelineArtSettings.Default.PropertyChanged += (s, e) =>
            {
                (ExecuteCommand as ActionCommand)?.RaiseCanExecuteChanged();
            };
        }

        private bool CanExecute()
        {
            var settings = TimelineArtSettings.Default;
            return !string.IsNullOrEmpty(settings.ImagePath) && File.Exists(settings.ImagePath);
        }

        private async Task ExecuteAsync()
        {
            if (_timeline == null || _undoRedoManager == null) return;

            var settings = TimelineArtSettings.Default;
            StatusMessage = $"画像を解析中 ({settings.ColorMode.ToString()})...";

            try
            {
                var blueprints = await Task.Run(() => CreateBlueprints(settings));
                StatusMessage = $"タイムラインに {blueprints.Count} 個のアイテムを配置中...";

                int addedCount = 0;
                Type timelineType = _timeline.GetType();

                var tryAddItemsMethod = timelineType.GetMethod("TryAddItems", BindingFlags.Public | BindingFlags.Instance);
                if (tryAddItemsMethod != null)
                {
                    var parameters = tryAddItemsMethod.GetParameters();

                    foreach (var bp in blueprints)
                    {
                        object? item = CreateItemInstance(bp.ItemType);
                        if (item != null)
                        {
                            SetItemProperty(item, "Length", bp.Length);

                            IItem[] itemsArray = new IItem[] { (IItem)item };

                            if (parameters.Length == 4)
                            {
                                tryAddItemsMethod.Invoke(_timeline, new object[4] { itemsArray, bp.Frame, bp.Layer, true });
                            }
                            else if (parameters.Length == 3)
                            {
                                tryAddItemsMethod.Invoke(_timeline, new object[3] { itemsArray, bp.Frame, bp.Layer });
                            }

                            SetItemProperty(item, "Layer", bp.Layer);
                            SetItemProperty(item, "Frame", bp.Frame);

                            addedCount++;
                        }
                    }
                }

                _undoRedoManager.Record();
                StatusMessage = $"完了！ タイムラインに {addedCount} 個のアイテムでアートを描きました。";
            }
            catch (Exception ex)
            {
                StatusMessage = $"エラー: {ex.Message}";
                System.Windows.MessageBox.Show(ex.ToString(), "エラー", MessageBoxButton.OK, MessageBoxImage.Error);
            }
        }

        private class ItemBlueprint
        {
            public string ItemType { get; set; } = "";
            public int Layer { get; set; }
            public int Frame { get; set; }
            public int Length { get; set; }
        }

        private List<ItemBlueprint> CreateBlueprints(TimelineArtSettings settings)
        {
            List<ItemBlueprint> blueprints = new List<ItemBlueprint>();

            BitmapImage bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.UriSource = new Uri(settings.ImagePath);
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.EndInit();
            bmp.Freeze();

            int targetHeight = settings.LayerCount;
            if (targetHeight <= 0) targetHeight = 10;

            double ratio = (double)targetHeight / bmp.PixelHeight;
            int targetWidth = (int)(bmp.PixelWidth * ratio * 1.5);
            if (targetWidth <= 0) targetWidth = 1;

            TransformedBitmap resized = new TransformedBitmap(bmp, new ScaleTransform((double)targetWidth / bmp.PixelWidth, ratio));
            resized.Freeze();

            int width = resized.PixelWidth;
            int height = resized.PixelHeight;

            int stride = (width * resized.Format.BitsPerPixel + 7) / 8;
            byte[] pixels = new byte[height * stride];
            resized.CopyPixels(pixels, stride, 0);

            int bpp = resized.Format.BitsPerPixel / 8;
            bool hasAlpha = resized.Format == PixelFormats.Bgra32 || resized.Format == PixelFormats.Prgba64;

            int currentFrame = _timeline?.CurrentFrame ?? 0;
            int startLayer = settings.StartLayer;

            // ==========================================
            // ストライプ混色(PWM)モード
            // ==========================================
            if (settings.ColorMode == ArtColorMode.Stripe)
            {
                for (int y = 0; y < height; y++)
                {
                    for (int x = 0; x < width; x++)
                    {
                        int idx = y * stride + x * bpp;
                        byte b = pixels[idx];
                        byte g = pixels[idx + 1];
                        byte r = pixels[idx + 2];
                        byte a = hasAlpha ? pixels[idx + 3] : (byte)255;

                        if (a < 128 || (r == 0 && g == 0 && b == 0)) continue;

                        int total = r + g + b;

                        // RGBの割合に応じて、FrameScale(1ドットの長さ)を分配する
                        int lenR = (int)Math.Round((double)r / total * settings.FrameScale, MidpointRounding.AwayFromZero);
                        int lenG = (int)Math.Round((double)g / total * settings.FrameScale, MidpointRounding.AwayFromZero);
                        int lenB = settings.FrameScale - lenR - lenG;

                        if (lenB < 0)
                        {
                            if (lenR >= lenG) lenR += lenB;
                            else lenG += lenB;
                            lenB = 0;
                        }

                        int startF = currentFrame + (x * settings.FrameScale);
                        int layer = startLayer + y;

                        if (lenR > 0)
                        {
                            blueprints.Add(new ItemBlueprint { ItemType = "AudioItem", Layer = layer, Frame = startF, Length = lenR });
                            startF += lenR;
                        }
                        if (lenG > 0)
                        {
                            // ★ 修正箇所：VideoItem から EffectItem (緑) に変更！
                            blueprints.Add(new ItemBlueprint { ItemType = "EffectItem", Layer = layer, Frame = startF, Length = lenG });
                            startF += lenG;
                        }
                        if (lenB > 0)
                        {
                            blueprints.Add(new ItemBlueprint { ItemType = "ShapeItem", Layer = layer, Frame = startF, Length = lenB });
                        }
                    }
                }
                return blueprints;
            }

            // ==========================================
            // ベタ塗り ＆ ディザリング モード
            // ==========================================
            double[] rBuf = new double[width * height];
            double[] gBuf = new double[width * height];
            double[] bBuf = new double[width * height];
            double[] aBuf = new double[width * height];

            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int idx = y * stride + x * bpp;
                    int bufIdx = y * width + x;
                    bBuf[bufIdx] = pixels[idx];
                    gBuf[bufIdx] = pixels[idx + 1];
                    rBuf[bufIdx] = pixels[idx + 2];
                    aBuf[bufIdx] = hasAlpha ? pixels[idx + 3] : 255.0;
                }
            }

            bool useDithering = settings.ColorMode == ArtColorMode.Dither;

            for (int y = 0; y < height; y++)
            {
                string? currentRunColor = null;
                int currentRunStart = 0;
                int currentRunLength = 0;

                for (int x = 0; x < width; x++)
                {
                    int bufIdx = y * width + x;
                    double a = aBuf[bufIdx];

                    if (a < 128)
                    {
                        ProcessRun(ref currentRunColor, ref currentRunStart, ref currentRunLength, "Transparent", x, y, startLayer, currentFrame, settings.FrameScale, blueprints);
                        continue;
                    }

                    string colorType;

                    if (useDithering)
                    {
                        double oldR = rBuf[bufIdx];
                        double oldG = gBuf[bufIdx];
                        double oldB = bBuf[bufIdx];

                        byte cR = (byte)Math.Clamp(oldR, 0, 255);
                        byte cG = (byte)Math.Clamp(oldG, 0, 255);
                        byte cB = (byte)Math.Clamp(oldB, 0, 255);

                        colorType = GetClosestItemColorAndRGB(cR, cG, cB, out int newR, out int newG, out int newB);

                        double errR = oldR - newR;
                        double errG = oldG - newG;
                        double errB = oldB - newB;

                        DistributeError(rBuf, gBuf, bBuf, width, height, x + 1, y, errR, errG, errB, 7.0 / 16.0);
                        DistributeError(rBuf, gBuf, bBuf, width, height, x - 1, y + 1, errR, errG, errB, 3.0 / 16.0);
                        DistributeError(rBuf, gBuf, bBuf, width, height, x, y + 1, errR, errG, errB, 5.0 / 16.0);
                        DistributeError(rBuf, gBuf, bBuf, width, height, x + 1, y + 1, errR, errG, errB, 1.0 / 16.0);
                    }
                    else
                    {
                        byte cR = (byte)rBuf[bufIdx];
                        byte cG = (byte)gBuf[bufIdx];
                        byte cB = (byte)bBuf[bufIdx];
                        colorType = GetClosestItemColorAndRGB(cR, cG, cB, out _, out _, out _);
                    }

                    ProcessRun(ref currentRunColor, ref currentRunStart, ref currentRunLength, colorType, x, y, startLayer, currentFrame, settings.FrameScale, blueprints);
                }
                ProcessRun(ref currentRunColor, ref currentRunStart, ref currentRunLength, null, width, y, startLayer, currentFrame, settings.FrameScale, blueprints);
            }

            return blueprints;
        }

        private void ProcessRun(ref string? currentRunColor, ref int currentRunStart, ref int currentRunLength, string? newColor, int x, int y, int startLayer, int currentFrame, int frameScale, List<ItemBlueprint> blueprints)
        {
            if (newColor == currentRunColor)
            {
                if (newColor != null) currentRunLength++;
            }
            else
            {
                if (currentRunColor != null && currentRunColor != "Transparent")
                {
                    blueprints.Add(new ItemBlueprint
                    {
                        ItemType = currentRunColor,
                        Layer = startLayer + y,
                        Frame = currentFrame + (currentRunStart * frameScale),
                        Length = currentRunLength * frameScale
                    });
                }
                currentRunColor = newColor;
                currentRunStart = x;
                currentRunLength = 1;
            }
        }

        private void DistributeError(double[] rBuf, double[] gBuf, double[] bBuf, int width, int height, int x, int y, double errR, double errG, double errB, double factor)
        {
            if (x >= 0 && x < width && y >= 0 && y < height)
            {
                int idx = y * width + x;
                rBuf[idx] += errR * factor;
                gBuf[idx] += errG * factor;
                bBuf[idx] += errB * factor;
            }
        }

        private string GetClosestItemColorAndRGB(byte r, byte g, byte b, out int newR, out int newG, out int newB)
        {
            int distBlue = GetColorDistance(r, g, b, 0, 0, 255);
            int distLightBlue = GetColorDistance(r, g, b, 0, 255, 255);
            int distRed = GetColorDistance(r, g, b, 255, 0, 0);
            int distGreen = GetColorDistance(r, g, b, 0, 255, 0);

            int min = Math.Min(Math.Min(distBlue, distLightBlue), Math.Min(distRed, distGreen));

            if (min == distBlue)
            {
                newR = 0; newG = 0; newB = 255;
                return "ShapeItem";
            }
            if (min == distLightBlue)
            {
                newR = 0; newG = 255; newB = 255;
                return "GroupItem"; // 水色
            }
            if (min == distRed)
            {
                newR = 255; newG = 0; newB = 0;
                return "AudioItem";
            }

            newR = 0; newG = 255; newB = 0;
            return "EffectItem";
        }

        private int GetColorDistance(byte r1, byte g1, byte b1, byte r2, byte g2, byte b2)
        {
            return (r1 - r2) * (r1 - r2) + (g1 - g2) * (g1 - g2) + (b1 - b2) * (b1 - b2);
        }

        private object? CreateItemInstance(string className)
        {
            try
            {
                Type? type = typeof(VideoItem).Assembly.GetType("YukkuriMovieMaker.Project.Items." + className);
                if (type != null)
                {
                    return Activator.CreateInstance(type);
                }
            }
            catch { }

            if (className == "ShapeItem" || className == "GroupItem")
            {
                return new TextItem();
            }
            return new VideoItem();
        }

        private void SetItemProperty(object item, string propertyName, object value)
        {
            try
            {
                var prop = item.GetType().GetProperty(propertyName);
                if (prop != null && prop.CanWrite)
                {
                    prop.SetValue(item, value);
                }
            }
            catch { }
        }

        public void SetTimelineToolInfo(TimelineToolInfo info)
        {
            _timeline = info.Timeline;
            _undoRedoManager = info.UndoRedoManager;
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        protected void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
    }
}