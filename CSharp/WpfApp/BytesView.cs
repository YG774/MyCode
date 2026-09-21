using System.Windows;
using System.Windows.Documents;

namespace WpfApp
{
    public class BytesView : FrameworkElement
    {
        public BytesView()
        {
        }

        public static readonly DependencyProperty BytesSourceProperty = DependencyProperty.Register(nameof(BytesSource), typeof(byte[]), typeof(BytesView),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsMeasure, new PropertyChangedCallback(OnBytesSourceChanged)));

        private static void OnBytesSourceChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            ;
        }

        public byte[] BytesSource
        {
            get => (byte[])GetValue(BytesSourceProperty);
            set => SetValue(BytesSourceProperty, value);
        }

        public static readonly DependencyProperty FontSizeProperty = TextElement.FontSizeProperty.AddOwner(typeof(BytesView));
        public double FontSize
        {
            get { return (double)GetValue(FontSizeProperty); }
            set { SetValue(FontSizeProperty, value); }
        }
    }
}
