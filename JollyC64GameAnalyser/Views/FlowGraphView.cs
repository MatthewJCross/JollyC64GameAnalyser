using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using JollyC64GameAnalyser.ViewModels;
namespace JollyC64GameAnalyser.Views;
public sealed class FlowGraphView : FrameworkElement
{
    public static readonly DependencyProperty BlocksProperty=DependencyProperty.Register(nameof(Blocks),typeof(IEnumerable<FlowBlock>),typeof(FlowGraphView),new FrameworkPropertyMetadata(null,FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty EdgesProperty=DependencyProperty.Register(nameof(Edges),typeof(IEnumerable<FlowEdge>),typeof(FlowGraphView),new FrameworkPropertyMetadata(null,FrameworkPropertyMetadataOptions.AffectsRender));
    public static readonly DependencyProperty SelectedProperty=DependencyProperty.Register(nameof(Selected),typeof(FlowBlock),typeof(FlowGraphView),new FrameworkPropertyMetadata(null,FrameworkPropertyMetadataOptions.BindsTwoWayByDefault|FrameworkPropertyMetadataOptions.AffectsRender));
    public IEnumerable<FlowBlock>? Blocks {get=> (IEnumerable<FlowBlock>?)GetValue(BlocksProperty);
        set=>SetValue(BlocksProperty,value);}
    public IEnumerable<FlowEdge>? Edges {get=> (IEnumerable<FlowEdge>?)GetValue(EdgesProperty);
        set=>SetValue(EdgesProperty,value);}
    public FlowBlock? Selected {get=>(FlowBlock?)GetValue(SelectedProperty);
        set=>SetValue(SelectedProperty,value);}
    double zoom=1;
     Vector offset=new(12,12);
     Point last;
     bool dragging;
    readonly Dictionary<ushort,(Rect Rect,FlowBlock Block)> positions=new();
    protected override void OnRender(DrawingContext dc){base.OnRender(dc);
        dc.DrawRectangle(Brushes.Black,null,new Rect(RenderSize));
        dc.PushClip(new RectangleGeometry(new Rect(RenderSize)));
        dc.PushTransform(new TranslateTransform(offset.X,offset.Y));
        dc.PushTransform(new ScaleTransform(zoom,zoom));
        positions.Clear();
        int i=0;
        foreach(var b in (Blocks??Enumerable.Empty<FlowBlock>()).Take(1000)){positions[b.Address]=(new Rect(i%3*310,i/3*130,285,110),b);
            i++;}foreach(var e in Edges??Enumerable.Empty<FlowEdge>()){if(!positions.TryGetValue(e.From,out var a)||!positions.TryGetValue(e.To,out var b))continue;
            var p=new Point(a.Rect.Right,a.Rect.Top+20);
            var q=new Point(b.Rect.Left,b.Rect.Top+20);
            var pen=new Pen(e.Kind=="Call"?Brushes.Gold:e.Kind=="Taken"?Brushes.LightGreen:Brushes.SlateGray,1.5);
            dc.DrawLine(pen,p,q);
            var v=p-q;
            if(v.Length>0){v.Normalize();
                var side=new Vector(-v.Y,v.X);
                dc.DrawLine(pen,q,q+v*9+side*4);
                dc.DrawLine(pen,q,q+v*9-side*4);}}foreach(var item in positions.Values){var r=item.Rect;
            var b=item.Block;
            dc.DrawRoundedRectangle(b.Hits>0?Brushes.DarkSlateGray:Brushes.MidnightBlue,new Pen(Selected?.Address==b.Address?Brushes.Gold:Brushes.Gray,1),r,4,4);
            var text=new FormattedText($"{b.Location}  hits {b.Hits}\n"+string.Join("\n",b.Text.Split('\n').Take(5)),System.Globalization.CultureInfo.InvariantCulture,FlowDirection.LeftToRight,new Typeface("Consolas"),12,Brushes.White,VisualTreeHelper.GetDpi(this).PixelsPerDip){MaxTextWidth=275,MaxTextHeight=100,Trimming=TextTrimming.CharacterEllipsis};
            dc.DrawText(text,r.TopLeft+new Vector(5,5));}dc.Pop();
        dc.Pop();
        dc.Pop();}
    protected override void OnMouseWheel(MouseWheelEventArgs e){var p=e.GetPosition(this);
        var old=zoom;
        zoom=Math.Clamp(zoom*(e.Delta>0?1.15:1/1.15),0.15,3);
        offset=(Vector)p-((Vector)p-offset)*(zoom/old);
        InvalidateVisual();
        e.Handled=true;}
    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e){var p=e.GetPosition(this);
        var world=(Point)(((Vector)p-offset)/zoom);
        foreach(var b in positions.Values)if(b.Rect.Contains(world)){SetCurrentValue(SelectedProperty,b.Block);
            return;}last=p;
        dragging=CaptureMouse();}
    protected override void OnMouseMove(MouseEventArgs e){if(!dragging)return;
        var p=e.GetPosition(this);
        offset+=p-last;
        last=p;
        InvalidateVisual();}
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e){dragging=false;
        ReleaseMouseCapture();}
    protected override void OnLostMouseCapture(MouseEventArgs e){dragging=false;
        base.OnLostMouseCapture(e);}
}
