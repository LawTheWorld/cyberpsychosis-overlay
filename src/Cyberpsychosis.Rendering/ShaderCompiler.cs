using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using Cyberpsychosis.Core.Diagnostics;
using Cyberpsychosis.Core.Settings;
using SharpGen.Runtime;
using Vortice.D3DCompiler;

namespace Cyberpsychosis.Rendering;

public static class ShaderSource
{
    /// <summary>Loads an HLSL file embedded from the repository's shaders/ folder.</summary>
    public static string Load(string fileName)
    {
        var asm = Assembly.GetExecutingAssembly();
        using var stream = asm.GetManifestResourceStream("Shaders." + fileName)
                           ?? throw new FileNotFoundException($"Embedded shader '{fileName}' not found.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}

/// <summary>
/// Compiles HLSL with the system d3dcompiler_47 and caches bytecode on disk (keyed by a hash of the
/// source, entry point and profile) so subsequent launches skip compilation.
/// </summary>
public static class ShaderCompiler
{
    // One compile at a time: a background warm-up and the overlay's first start never compile twice or race on
    // the cache file; the second caller waits and then reads the cached bytecode.
    private static readonly object CompileGate = new();

    public static ReadOnlyMemory<byte> Compile(string source, string entryPoint, string profile, string sourceName)
    {
        lock (CompileGate) return CompileLocked(source, entryPoint, profile, sourceName);
    }

    private static ReadOnlyMemory<byte> CompileLocked(string source, string entryPoint, string profile, string sourceName)
    {
        var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{profile}|{entryPoint}|v1|{source}")))[..32];
        var cacheFile = Path.Combine(AppPaths.ShaderCacheDir, $"{entryPoint}-{profile}-{key}.cso");
        try
        {
            if (File.Exists(cacheFile)) return File.ReadAllBytes(cacheFile);
        }
        catch (IOException ex) { Log.Warn($"Shader cache read failed: {ex.Message}"); }

        ReadOnlyMemory<byte> code;
        try
        {
            code = Compiler.Compile(source, entryPoint, sourceName, profile, ShaderFlags.OptimizationLevel3, EffectFlags.None);
        }
        catch (SharpGenException ex)
        {
            throw new InvalidOperationException($"Shader compilation failed for {entryPoint} ({profile}): {ex.Message}", ex);
        }
        if (code.IsEmpty) throw new InvalidOperationException($"Shader compilation produced no bytecode for {entryPoint}.");

        try
        {
            Directory.CreateDirectory(AppPaths.ShaderCacheDir);
            File.WriteAllBytes(cacheFile, code.ToArray());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn($"Shader cache write failed: {ex.Message}"); }
        Log.Info($"Compiled shader {entryPoint} ({profile}), {code.Length} bytes.");
        return code;
    }
}
