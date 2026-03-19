using System;
using TimelineArt.View;
using TimelineArt.ViewModel;
using YukkuriMovieMaker.Plugin;

namespace TimelineArt
{
    public class TimelineArtPlugin : IToolPlugin
    {
        public string Name => "タイムラインアートメーカー";
        public Type ViewModelType => typeof(TimelineArtViewModel);
        public Type ViewType => typeof(TimelineArtControl);
    }
}