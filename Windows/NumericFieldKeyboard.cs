using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
namespace MaestriniDev.Windows;
public static class NumericFieldKeyboard
{
    public static readonly DependencyProperty EnabledProperty=DependencyProperty.RegisterAttached("Enabled",typeof(bool),typeof(NumericFieldKeyboard),new PropertyMetadata(false,Changed));
    public static bool GetEnabled(DependencyObject d)=>(bool)d.GetValue(EnabledProperty);
    public static void SetEnabled(DependencyObject d,bool value)=>d.SetValue(EnabledProperty,value);
    public static readonly DependencyProperty StepProperty=DependencyProperty.RegisterAttached("Step",typeof(double),typeof(NumericFieldKeyboard),new PropertyMetadata(double.NaN));
    public static double GetStep(DependencyObject d)=>(double)d.GetValue(StepProperty);
    public static void SetStep(DependencyObject d,double value){d.SetValue(StepProperty,value);SetEnabled(d,true);}
    private static void Changed(DependencyObject d,DependencyPropertyChangedEventArgs e){if(d is TextBox box){box.PreviewKeyDown-=OnKey;if((bool)e.NewValue)box.PreviewKeyDown+=OnKey;}}
    private static void OnKey(object sender,KeyEventArgs e)
    {
        if(sender is not TextBox box||box.IsReadOnly||!box.IsEnabled||box.AcceptsReturn||e.Key is not(Key.Up or Key.Down))return;
        var step=GetStep(box);var binding=box.GetBindingExpression(TextBox.TextProperty);
        if(double.IsNaN(step))
        {
            var type=binding?.ResolvedSource?.GetType().GetProperty(binding.ResolvedSourcePropertyName??"")?.PropertyType;
            type=Nullable.GetUnderlyingType(type??typeof(string))??type;
            if(type is null||!new[]{typeof(double),typeof(float),typeof(decimal),typeof(int),typeof(long),typeof(short)}.Contains(type))return;
            step=type==typeof(int)||type==typeof(long)||type==typeof(short)?1:0.01;
        }
        if(!double.TryParse(box.Text.Replace(',','.'),NumberStyles.Float,CultureInfo.InvariantCulture,out var value)||!double.IsFinite(value)||!double.IsFinite(step)||step<=0)return;
        var factor=(Keyboard.Modifiers&ModifierKeys.Shift)!=0?10:(Keyboard.Modifiers&ModifierKeys.Control)!=0?0.1:1;
        var next=Math.Round(value+(e.Key==Key.Up?1:-1)*step*factor,9);if(!double.IsFinite(next))return;
        box.SetCurrentValue(TextBox.TextProperty,next.ToString("0.#########",CultureInfo.InvariantCulture));
        binding?.UpdateSource();box.CaretIndex=box.Text.Length;e.Handled=true;
    }
}
