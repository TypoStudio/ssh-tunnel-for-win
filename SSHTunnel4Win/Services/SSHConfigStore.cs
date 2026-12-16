using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using SSHTunnel4Win.Models;

namespace SSHTunnel4Win.Services;

public class SSHConfigStore
{
    public List<SSHConfigEntry> Entries { get; private set; } = new();
    public List<string> ConfigFiles { get; private set; } = new();
    public event Action? EntriesChanged;
    // 마지막으로 읽거나 쓴 시점의 파일 수정 시각. 앱 밖에서 파일이 바뀌었는지 볼 때 쓴다.
    private Dictionary<string, DateTime?> _fileStamps = new();

    public SSHConfigStore()
    {
        Load();
    }

    public void Load()
    {
        Entries = SSHConfigParser.ParseAll();
        ConfigFiles = SSHConfigParser.ConfigFiles();
        _fileStamps = Stamps(ConfigFiles);
        EntriesChanged?.Invoke();
    }

    /// <summary>설정 파일이 앱 밖에서 바뀌었으면 다시 읽는다.
    /// 앱을 켠 뒤 다른 곳에서 고친 내용을 메모리의 옛 내용으로 덮어쓰지 않도록, 저장 전과 항목을 열 때 부른다.
    /// 파일과 Host가 같은 항목은 Id를 그대로 두어 목록 선택이 풀리지 않게 한다.</summary>
    public void ReloadIfChangedOnDisk()
    {
        var files = SSHConfigParser.ConfigFiles();
        var stamps = Stamps(files);
        if (files.SequenceEqual(ConfigFiles) && SameStamps(stamps, _fileStamps)) return;

        var previous = new List<SSHConfigEntry>(Entries);
        var fresh = SSHConfigParser.ParseAll();
        foreach (var entry in fresh)
        {
            var index = previous.FindIndex(e => e.SourceFile == entry.SourceFile && e.Host == entry.Host);
            if (index < 0) continue;
            entry.Id = previous[index].Id;
            previous.RemoveAt(index);
        }
        Entries = fresh;
        ConfigFiles = files;
        _fileStamps = stamps;
        EntriesChanged?.Invoke();
    }

    public void Update(SSHConfigEntry entry)
    {
        ReloadIfChangedOnDisk();
        var index = Entries.FindIndex(e => e.Id == entry.Id);
        if (index < 0) return;
        var oldFile = Entries[index].SourceFile;
        Entries[index] = entry;
        SaveFile(entry.SourceFile);
        if (oldFile != entry.SourceFile)
            SaveFile(oldFile);
        EntriesChanged?.Invoke();
    }

    public void Add(SSHConfigEntry entry)
    {
        ReloadIfChangedOnDisk();
        Entries.Add(entry);
        SaveFile(entry.SourceFile);
        EntriesChanged?.Invoke();
    }

    public void Delete(Guid id)
    {
        ReloadIfChangedOnDisk();
        var entry = Entries.FirstOrDefault(e => e.Id == id);
        if (entry == null) return;
        var file = entry.SourceFile;
        Entries.RemoveAll(e => e.Id == id);
        SaveFile(file);
        EntriesChanged?.Invoke();
    }

    public void ToggleComment(Guid id)
    {
        ReloadIfChangedOnDisk();
        var index = Entries.FindIndex(e => e.Id == id);
        if (index < 0) return;
        Entries[index].Commented = !Entries[index].Commented;
        SaveFile(Entries[index].SourceFile);
        EntriesChanged?.Invoke();
    }

    public void MoveEntry(Guid id, int direction)
    {
        ReloadIfChangedOnDisk();
        var index = Entries.FindIndex(e => e.Id == id);
        if (index < 0) return;
        var file = Entries[index].SourceFile;
        var fileIndices = Entries.Select((e, i) => (e, i))
            .Where(x => x.e.SourceFile == file)
            .Select(x => x.i).ToList();
        var localPos = fileIndices.IndexOf(index);
        var targetLocalPos = localPos + direction;
        if (targetLocalPos < 0 || targetLocalPos >= fileIndices.Count) return;
        var targetIndex = fileIndices[targetLocalPos];
        (Entries[index], Entries[targetIndex]) = (Entries[targetIndex], Entries[index]);
        SaveFile(file);
        EntriesChanged?.Invoke();
    }

    public void MoveEntries(IEnumerable<Guid> ids, string targetFile)
    {
        ReloadIfChangedOnDisk();
        var affectedFiles = new HashSet<string> { targetFile };
        foreach (var id in ids)
        {
            var index = Entries.FindIndex(e => e.Id == id);
            if (index < 0) continue;
            affectedFiles.Add(Entries[index].SourceFile);
            Entries[index].SourceFile = targetFile;
        }
        foreach (var file in affectedFiles)
            SaveFile(file);
        EntriesChanged?.Invoke();
    }

    private void SaveFile(string filePath)
    {
        var fileEntries = Entries.Where(e => e.SourceFile == filePath).ToList();
        var mainConfig = SSHConfigParser.ConfigFiles().FirstOrDefault() ?? "";

        if (filePath == mainConfig)
        {
            var header = PreserveMainConfigHeader(filePath);
            var body = SSHConfigParser.Serialize(fileEntries);
            File.WriteAllText(filePath, header + body);
        }
        else
        {
            var content = SSHConfigParser.Serialize(fileEntries);
            File.WriteAllText(filePath, content);
        }
        _fileStamps[filePath] = Stamp(filePath);
    }

    private static DateTime? Stamp(string file) =>
        File.Exists(file) ? File.GetLastWriteTimeUtc(file) : null;

    private static Dictionary<string, DateTime?> Stamps(IEnumerable<string> files) =>
        files.Distinct().ToDictionary(f => f, Stamp);

    private static bool SameStamps(Dictionary<string, DateTime?> a, Dictionary<string, DateTime?> b) =>
        a.Count == b.Count && a.All(kv => b.TryGetValue(kv.Key, out var v) && v == kv.Value);

    private static string PreserveMainConfigHeader(string filePath)
    {
        if (!File.Exists(filePath)) return "";
        var existing = File.ReadAllText(filePath);
        var headerLines = new List<string>();
        foreach (var line in existing.Split('\n'))
        {
            var trimmed = line.Trim();
            if (trimmed.StartsWith("Host ", StringComparison.OrdinalIgnoreCase)) break;
            headerLines.Add(line);
        }
        if (headerLines.Count > 0 && !string.IsNullOrEmpty(headerLines.Last()))
            headerLines.Add("");
        return string.Join("\n", headerLines);
    }
}
