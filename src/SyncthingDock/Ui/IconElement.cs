using System;
using System.Windows;
using System.Windows.Media;

namespace SyncthingDock.Ui
{
    /// <summary>
    /// Renders a Phosphor-style 256 x 256 Geometry at the element's size, preserving the
    /// source viewBox so each icon keeps its intended optical padding.
    /// </summary>
    public class IconElement : FrameworkElement
    {
        private const double ViewBoxSize = 256.0;

        public static readonly DependencyProperty IconProperty = DependencyProperty.Register(
            "Icon", typeof(Geometry), typeof(IconElement),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public static readonly DependencyProperty FillProperty = DependencyProperty.Register(
            "Fill", typeof(Brush), typeof(IconElement),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

        public IconElement()
        {
            HorizontalAlignment = HorizontalAlignment.Center;
            VerticalAlignment = VerticalAlignment.Center;
            IsHitTestVisible = false;
            Focusable = false;
        }

        public Geometry Icon
        {
            get { return (Geometry)GetValue(IconProperty); }
            set { SetValue(IconProperty, value); }
        }

        public Brush Fill
        {
            get { return (Brush)GetValue(FillProperty); }
            set { SetValue(FillProperty, value); }
        }

        protected override void OnRender(DrawingContext drawingContext)
        {
            base.OnRender(drawingContext);

            Geometry icon = Icon;
            Brush fill = Fill;
            if (icon == null || fill == null) return;

            double width = ActualWidth;
            double height = ActualHeight;
            if (width <= 0 || height <= 0) return;

            double scale = Math.Min(width, height) / ViewBoxSize;
            if (scale <= 0) return;

            drawingContext.PushTransform(new TranslateTransform(
                (width - ViewBoxSize * scale) / 2.0,
                (height - ViewBoxSize * scale) / 2.0));
            drawingContext.PushTransform(new ScaleTransform(scale, scale));
            drawingContext.DrawGeometry(fill, null, icon);
            drawingContext.Pop();
            drawingContext.Pop();
        }
    }
}
