using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Markup;
using System.Windows.Input;
using System.Windows.Media.Imaging;
namespace ImageQuick;
internal static class Ui
{
    internal static SolidColorBrush Color(string value)=>Pixels.Frozen(new SolidColorBrush((Color)ColorConverter.ConvertFromString(value)));
    internal static void Theme(Window window,Options opt){
        bool dark=opt.Dark;
        foreach(var (name,value) in new[]{("Shell",dark?"#202326":"#F8F9F9"),("Stage",dark?"#151719":"#E9ECED"),("Panel",dark?"#292D30":"#FFFFFF"),("Ink",dark?"#EFF2F3":"#20292B"),("Muted",dark?"#B4BEC0":"#526165"),("Line",dark?"#454C50":"#D7DEDF"),("Hover",dark?"#394544":"#DBE8E5"),("Accent",dark?"#81D8C1":"#135F51")})window.Resources[name]=Color(value);
        window.SetResourceReference(Window.BackgroundProperty,"Shell");window.SetResourceReference(Window.ForegroundProperty,"Ink");window.FontFamily=new FontFamily("Segoe UI, Microsoft YaHei UI");window.FontSize=13;
        var resources=new ResourceDictionary{Source=new Uri("/ImageQuickAI;component/Controls.xaml",UriKind.Relative)};
        window.Resources.MergedDictionaries.Clear();window.Resources.MergedDictionaries.Add(resources);
    }
    internal static TextBlock Text(string s,double size=13,string color="Ink"){var t=new TextBlock{Text=s,FontSize=size,VerticalAlignment=VerticalAlignment.Center,TextWrapping=TextWrapping.Wrap};t.SetResourceReference(TextBlock.ForegroundProperty,color);return t;}
    internal static StackPanel Row()=>new(){Orientation=Orientation.Horizontal,VerticalAlignment=VerticalAlignment.Center};
    internal static Button Button(string label,string glyph,Action click,string? tip=null){
        var row=Row();if(glyph!=""){var icon=Text(glyph,15);icon.FontFamily=new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets");row.Children.Add(icon);}
        if(label!=""){var t=Text(label);if(glyph!="")t.Margin=new(7,0,0,0);row.Children.Add(t);}
        var b=new Button{Content=row,ToolTip=tip??label};System.Windows.Automation.AutomationProperties.SetName(b,tip??label);b.Click+=(_,_)=>click();return b;
    }
    internal static void Add(Grid g,UIElement el,int row,int col=0){Grid.SetRow(el,row);Grid.SetColumn(el,col);g.Children.Add(el);}
    internal static void Rows(Grid g,params GridLength[] heights){foreach(var h in heights)g.RowDefinitions.Add(new(){Height=h});}
    internal static GridLength Star=>new(1,GridUnitType.Star);
    internal static Border Bar(UIElement el,string fill,string side="bottom"){
        var b=new Border{Child=el,Padding=new(10,5,10,5),BorderThickness=side=="bottom"?new(0,0,0,1):new(0,1,0,0)};
        b.SetResourceReference(Border.BackgroundProperty,fill);b.SetResourceReference(Border.BorderBrushProperty,"Line");return b;
    }
    internal static Slider Slider(Panel parent,string title,int min,int max,int value,Action<int> change){
        var label=Text(title+"  ·  "+value);label.Margin=new(2,10,0,2);parent.Children.Add(label);
        var s=new Slider{Minimum=min,Maximum=max,Value=value,TickFrequency=1,IsSnapToTickEnabled=true,Margin=new(2,3,3,5)};s.ValueChanged+=(_,_)=>{var n=(int)s.Value;label.Text=title+"  ·  "+n;change(n);};parent.Children.Add(s);return s;
    }
    internal static CheckBox Check(Panel p,string text,bool value,Action<bool> changed){
        var b=new CheckBox{Content=text,IsChecked=value};b.Click+=(_,_)=>changed(b.IsChecked==true);p.Children.Add(b);return b;
    }
    internal static ComboBox Choice(Panel parent,string label,string[] vals,int index,Action<int> change){
        var t=Text(label);t.Margin=new(2,8,0,3);parent.Children.Add(t);var c=new ComboBox{ItemsSource=vals,SelectedIndex=Math.Clamp(index,0,vals.Length-1),Padding=new(6,3,6,3)};
        c.SelectionChanged+=(_,_)=>{if(c.SelectedIndex>=0)change(c.SelectedIndex);};parent.Children.Add(c);return c;
    }
}
internal sealed class Tile:Image
{
    internal static int Size=80;CancellationTokenSource? stop;
    public Tile(){Stretch=Stretch.UniformToFill;SnapsToDevicePixels=true;DataContextChanged+=(_,_)=>Reload();Loaded+=(_,_)=>Reload();Unloaded+=(_,_)=>{stop?.Cancel();stop?.Dispose();stop=null;Source=null;ToolTip=null;};}
    async void Reload(){stop?.Cancel();stop?.Dispose();stop=null;Source=null;ToolTip=null;if(!IsLoaded||DataContext is not string path)return;var c=stop=new();try{
        var img=await Gallery.Thumb(path,Size*2,c.Token);if(!c.IsCancellationRequested)Source=img;
    }catch(Exception ex) when (ex is not OutOfMemoryException){if(!c.IsCancellationRequested)ToolTip=ex.Message;}}
}

