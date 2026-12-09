using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace DeskFences.Services;

/// <summary>Bends the picture in slow waves and makes its vivid colours glow, all on the graphics card.</summary>
internal sealed class LiquidEffect : ShaderEffect
{
    // Every speed here is a multiple of 0.1, so the movement repeats after 20π seconds.
    private const string Source = """
        sampler2D picture : register(s0);
        float time : register(c0);
        float amount : register(c1);

        float4 main(float2 uv : TEXCOORD) : COLOR
        {
            float2 wave;
            wave.x = sin(uv.y * 9 + time * 0.7) + 0.5 * sin(uv.y * 17 - uv.x * 7 + time * 1.1);
            wave.y = sin(uv.x * 11 - time * 0.6) + 0.5 * sin(uv.x * 15 + uv.y * 9 + time * 0.9);

            // Still at the borders, so nothing outside the picture is ever shown.
            float2 border = saturate(min(uv, 1 - uv) * 25);
            float4 color = tex2D(picture, uv + wave * border * amount);

            // Works with any picture: the stronger a colour, the more it glows; greys stay as they are.
            float high = max(color.r, max(color.g, color.b));
            float low = min(color.r, min(color.g, color.b));
            float vivid = saturate((high - low - 0.2) * 2);
            float pulse = 0.5 + 0.5 * sin(time * 1.4 - (uv.x + uv.y) * 8);
            color.rgb += color.rgb * vivid * pulse * saturate(amount * 60);
            return color;
        }
        """;

    private static readonly PixelShader Shader = Compile();

    private static readonly DependencyProperty InputProperty =
        RegisterPixelShaderSamplerProperty("Input", typeof(LiquidEffect), 0);

    private static readonly DependencyProperty TimeProperty = DependencyProperty.Register(
        nameof(Time), typeof(double), typeof(LiquidEffect), new UIPropertyMetadata(0.0, PixelShaderConstantCallback(0)));

    private static readonly DependencyProperty AmountProperty = DependencyProperty.Register(
        nameof(Amount), typeof(double), typeof(LiquidEffect), new UIPropertyMetadata(0.0, PixelShaderConstantCallback(1)));

    public LiquidEffect()
    {
        PixelShader = Shader;
        UpdateShaderValue(InputProperty);
        UpdateShaderValue(TimeProperty);
        UpdateShaderValue(AmountProperty);
    }

    public double Time
    {
        get => (double)GetValue(TimeProperty);
        set => SetValue(TimeProperty, value);
    }

    /// <summary>How far the waves push the picture, as a fraction of its size.</summary>
    public double Amount
    {
        get => (double)GetValue(AmountProperty);
        set => SetValue(AmountProperty, value);
    }

    // The compiler ships with Windows, so no build tool is needed for the shader.
    private static PixelShader Compile()
    {
        var source = System.Text.Encoding.ASCII.GetBytes(Source);
        var result = D3DCompile(source, source.Length, null, IntPtr.Zero, IntPtr.Zero, "main", "ps_3_0", 0, 0,
            out var code, out _);
        if (result < 0 || code == null)
            throw new InvalidOperationException($"O efeito do papel de parede não compilou (0x{result:X8})");

        var bytes = new byte[(int)code.GetBufferSize()];
        Marshal.Copy(code.GetBufferPointer(), bytes, 0, bytes.Length);
        var shader = new PixelShader();
        shader.SetStreamSource(new MemoryStream(bytes));
        shader.Freeze();
        return shader;
    }

    [ComImport, Guid("8BA5FB08-5195-40e2-AC58-0D989C3A0102"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IBlob
    {
        [PreserveSig]
        IntPtr GetBufferPointer();

        [PreserveSig]
        nint GetBufferSize();
    }

    [DllImport("d3dcompiler_47.dll")]
    private static extern int D3DCompile(byte[] source, nint size, string? name, IntPtr defines, IntPtr include,
        string entryPoint, string target, uint flags1, uint flags2, out IBlob? code, out IBlob? errors);
}
