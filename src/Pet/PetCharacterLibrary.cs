using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

internal sealed class PetCharacterLibrary
{
    private readonly string directory;
    private readonly Dictionary<string,PetCharacterPack> installed = new Dictionary<string,PetCharacterPack>(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string,string> issues = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
    internal IEnumerable<string> Issues { get { return issues.Values; } }
    internal IEnumerable<PetAppearance> Appearances
    {
        get { return PetAppearance.All.Concat(installed.OrderBy(p => p.Key,StringComparer.Ordinal).SelectMany(p => p.Value.Appearances)); }
    }
    internal PetAppearance Find(string id, IDictionary<string,string> lastLooks = null)
    {
        var match = Appearances.FirstOrDefault(a => a.Id == id);
        if (match != null) return match;
        // A formerly imported role can become bundled without invalidating saved selections.
        match = PetAppearance.All.FirstOrDefault(a => id == "pack:" + a.Character.id + "/" + a.Id);
        if (match != null) return match;
        // A retired pose should not change the active character or its chat history.
        if (!string.IsNullOrEmpty(id))
        {
            foreach (var role in Appearances.Select(a => a.Character).Distinct())
            {
                string saved;
                if ((lastLooks != null && lastLooks.TryGetValue(role.id, out saved) && saved == id)
                    || id.StartsWith("pack:" + role.id + "/", StringComparison.Ordinal))
                    return role.Appearances[0];
            }
        }
        return PetAppearance.All[0];
    }

    internal PetCharacterLibrary(string directory)
    {
        this.directory = directory;
        try
        {
            if (!Directory.Exists(directory)) return;
            var bundledFiles = new HashSet<string>(PetAppearance.All.Select(a => FileName(a.Character)),StringComparer.OrdinalIgnoreCase);
            foreach (string file in Directory.GetFiles(directory,"*.petpack").OrderBy(p => p,StringComparer.OrdinalIgnoreCase))
            {
                // Keep the previous download on disk. The bundled revision supplies this menu entry.
                if (bundledFiles.Contains(Path.GetFileName(file))) continue;
                try
                {
                    byte[] bytes;
                    var pack = Read(file,out bytes);
                    PetPackAssets.Require(string.Equals(Path.GetFileName(file),FileName(pack),StringComparison.OrdinalIgnoreCase),"文件名与已安装的角色 ID 不符。");
                    installed.Add(pack.id,pack);
                }
                catch (Exception error)
                {
                    if (!IsPackError(error)) throw;
                    issues[file] = Path.GetFileName(file) + " · " + error.Message;
                }
            }
        }
        catch (IOException e) { issues[directory] = e.Message; }
        catch (UnauthorizedAccessException e) { issues[directory] = e.Message; }
    }
    internal static bool IsPackError(Exception e)
    {
        return e is InvalidDataException || e is IOException || e is UnauthorizedAccessException ||
            e is ArgumentException || e is InvalidOperationException || e is NotSupportedException ||
            e is FormatException || e is OverflowException || e is System.Runtime.InteropServices.COMException;
    }
    private static string FileName(PetCharacterPack pack) { return "pack-" + pack.id + ".petpack"; }
    private static PetCharacterPack Read(string path,out byte[] bytes)
    {
        using (var stream = new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read | FileShare.Delete))
        {
            PetPackAssets.Require(stream.Length > 0 && stream.Length <= PetPackAssets.MaxBytes,"角色包文件过大或为空。");
            using (var reader = new BinaryReader(stream)) bytes = reader.ReadBytes((int)stream.Length);
        }
        var assets = PetPackAssets.ReadArchive(bytes);
        var pack = PetCharacterPack.Read(assets,"pet.json");
        PetPackAssets.Require(!PetAppearance.All.Any(a => a.Character.id == pack.id),"这个角色 ID 已用于内置角色。");
        assets.VerifyImages();
        foreach (var look in pack.Appearances.Where(a => a.ValidateOutlineOnImport))
            PetPackAssets.Require(look.AlertOutline != null,"立绘轮廓无效。");
        return pack;
    }
    internal PetCharacterPack Import(string source)
    {
        byte[] bytes;
        var pack = Read(source,out bytes);
        Directory.CreateDirectory(directory);
        string dest = Path.Combine(directory,FileName(pack));
        string staging = Path.Combine(directory,Guid.NewGuid().ToString("N")+".tmp");
        try
        {
            File.WriteAllBytes(staging,bytes);
            if (File.Exists(dest)) File.Replace(staging,dest,null,true);
            else File.Move(staging,dest);
        }
        finally { if (File.Exists(staging)) File.Delete(staging); }
        installed[pack.id] = pack;
        issues.Remove(dest);
        return pack;
    }
}
