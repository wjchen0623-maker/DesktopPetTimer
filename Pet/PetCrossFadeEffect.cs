using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

// Installed once on the character. At Amount=1 it is an identity operation;
// keeping it attached avoids rebuilding the render pipeline at action boundaries.
internal sealed class PetCrossFadeEffect : ShaderEffect
{
    private static readonly PixelShader shader = LoadShader();
    public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty("Input", typeof(PetCrossFadeEffect), 0);
    public static readonly DependencyProperty PreviousProperty = RegisterPixelShaderSamplerProperty("Previous", typeof(PetCrossFadeEffect), 1);
    public static readonly DependencyProperty AmountProperty = DependencyProperty.Register("Amount", typeof(double), typeof(PetCrossFadeEffect),
        new UIPropertyMetadata(1.0, PixelShaderConstantCallback(0)));
    public Brush Input { get { return (Brush)GetValue(InputProperty); } set { SetValue(InputProperty, value); } }
    public Brush Previous { get { return (Brush)GetValue(PreviousProperty); } set { SetValue(PreviousProperty, value); } }
    public double Amount { get { return (double)GetValue(AmountProperty); } set { SetValue(AmountProperty, value); } }
    internal PetCrossFadeEffect()
    {
        PixelShader = shader;
        UpdateShaderValue(InputProperty); UpdateShaderValue(PreviousProperty); UpdateShaderValue(AmountProperty);
        Reset();
    }
    internal void Reset() { Amount = 1; Previous = ImplicitInput; }
    private static PixelShader LoadShader()
    {
        var value = new PixelShader();
        using (Stream stream = AppResources.Open("PetCrossFade.ps")) value.SetStreamSource(stream);
        value.Freeze(); return value;
    }
}
