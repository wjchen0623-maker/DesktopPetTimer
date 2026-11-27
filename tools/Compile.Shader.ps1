param([Parameter(Mandatory)][string]$ProjectRoot)
$ErrorActionPreference = 'Stop'
# Compile with the Windows component already required by .NET Framework WPF.
# Only the tiny bytecode is embedded in the EXE; no compiler is invoked at runtime.
if (-not ('PetShaderCompiler' -as [type])) {
    Add-Type -TypeDefinition @'
using System;
using System.IO;
using System.Runtime.InteropServices;
public static class PetShaderCompiler {
    [ComImport, Guid("8BA5FB08-5195-40e2-AC58-0D989C3A0102"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface Blob {
        [PreserveSig] IntPtr GetBufferPointer();
        [PreserveSig] UIntPtr GetBufferSize();
    }
    [DllImport("d3dcompiler_47.dll", CharSet=CharSet.Ansi)]
    static extern int D3DCompile(byte[] data, UIntPtr length, string name, IntPtr defines, IntPtr include,
        string entry, string target, uint flags, uint effectFlags, out Blob code, out Blob errors);
    public static void Compile(string input, string output) {
        byte[] source = File.ReadAllBytes(input); Blob code = null, errors = null;
        try {
            int hr = D3DCompile(source, new UIntPtr((uint)source.Length), Path.GetFileName(input), IntPtr.Zero, IntPtr.Zero,
                "main", "ps_2_0", 0x8000, 0, out code, out errors);
            if (hr < 0) throw new InvalidOperationException(errors == null ? "Shader compilation failed: " + hr : Marshal.PtrToStringAnsi(errors.GetBufferPointer()));
            byte[] bytes = new byte[(int)code.GetBufferSize().ToUInt64()];
            Marshal.Copy(code.GetBufferPointer(), bytes, 0, bytes.Length); File.WriteAllBytes(output, bytes);
        } finally {
            if (code != null) Marshal.ReleaseComObject(code);
            if (errors != null) Marshal.ReleaseComObject(errors);
        }
    }
}
'@
}
$shaderDirectory = Join-Path $ProjectRoot 'build\shaders'
New-Item -ItemType Directory -Path $shaderDirectory -Force | Out-Null
$destination = Join-Path $shaderDirectory 'PetCrossFade.ps'
[PetShaderCompiler]::Compile((Join-Path $ProjectRoot 'src\Pet\PetCrossFade.hlsl'), $destination)
$destination
