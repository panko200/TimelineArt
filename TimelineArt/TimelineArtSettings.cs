using System.ComponentModel.DataAnnotations;
using YukkuriMovieMaker.Plugin;

namespace TimelineArt.Setting
{
    // ★追加：描画モードの選択肢
    public enum ArtColorMode
    {
        [Display(Name = "ベタ塗り (近似色単色)")]
        Solid, [Display(Name = "ディザリング (誤差拡散)")]
        Dither, [Display(Name = "ストライプ混色 (1ドット内分割)")]
        Stripe
    }

    internal class TimelineArtSettings : SettingsBase<TimelineArtSettings>
    {
        public override SettingsCategory Category => SettingsCategory.None;
        public override string Name => "タイムラインアート設定";
        public override bool HasSettingView => true;
        public override object? SettingView => new View.TimelineArtSettingsView();

        private string imagePath = "";
        public string ImagePath { get => imagePath; set => Set(ref imagePath, value); }

        private int frameScale = 5;
        public int FrameScale { get => frameScale; set => Set(ref frameScale, value); }

        private int layerCount = 10;
        public int LayerCount { get => layerCount; set => Set(ref layerCount, value); }

        private int startLayer = 1;
        public int StartLayer { get => startLayer; set => Set(ref startLayer, value); }

        // ★追加：モード選択プロパティ
        private ArtColorMode colorMode = ArtColorMode.Solid;
        public ArtColorMode ColorMode { get => colorMode; set => Set(ref colorMode, value); }

        public override void Initialize() { }
    }
}