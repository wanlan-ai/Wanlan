using System.IO;
using System.Text.Json;

namespace Wanlan.Desktop.Services;

internal sealed class SessionRecord
{
    public string Id { get; set; } = string.Empty;

    public string Title { get; set; } = string.Empty;

    public bool Pinned { get; set; }

    public bool Archived { get; set; }
}

/// <summary>会话侧栏的元数据：顺序、标题、置顶、归档，落在 .wanlan/sessions/index.json。</summary>
internal sealed class SessionCatalogStore
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { WriteIndented = true };

    private readonly string _file;
    private readonly string _sessionsDirectory;
    private List<SessionRecord> _records = [];

    private SessionCatalogStore(string workspaceRoot)
    {
        _sessionsDirectory = WorkspaceLayout.SessionsDirectory(workspaceRoot);
        _file = Path.Combine(_sessionsDirectory, "index.json");
    }

    public IReadOnlyList<SessionRecord> Records => _records;

    public static SessionCatalogStore Load(string workspaceRoot)
    {
        var store = new SessionCatalogStore(workspaceRoot);
        try
        {
            if (File.Exists(store._file))
            {
                var loaded = JsonSerializer.Deserialize<SessionIndex>(File.ReadAllText(store._file), Json);
                store._records = loaded?.Sessions ?? [];
            }
        }
        catch
        {
            store._records = [];
        }

        // 清理已被删除的会话记录
        store._records.RemoveAll(record => !File.Exists(store.SessionFile(record.Id)));
        return store;
    }

    public void Ensure(string id, string title)
    {
        var record = Find(id);
        if (record is null)
        {
            _records.Add(new SessionRecord { Id = id, Title = title });
            return;
        }

        if (string.IsNullOrWhiteSpace(record.Title) && !string.IsNullOrWhiteSpace(title))
        {
            record.Title = title;
        }
    }

    public void Rename(string id, string title)
    {
        if (Find(id) is { } record)
        {
            record.Title = title;
        }
    }

    public void SetPinned(string id, bool pinned)
    {
        if (Find(id) is { } record)
        {
            record.Pinned = pinned;
        }
    }

    public void SetArchived(string id, bool archived)
    {
        if (Find(id) is { } record)
        {
            record.Archived = archived;
        }
    }

    /// <summary>把 id 移动到 targetId 之前（拖拽排序）。</summary>
    public void MoveBefore(string id, string targetId)
    {
        if (id == targetId)
        {
            return;
        }

        var source = Find(id);
        var target = Find(targetId);
        if (source is null || target is null)
        {
            return;
        }

        _records.Remove(source);
        _records.Insert(_records.IndexOf(target), source);
    }

    public void Remove(string id)
    {
        _records.RemoveAll(record => record.Id == id);
        TryDelete(SessionFile(id));
        TryDelete(Path.Combine(_sessionsDirectory, $"{id}.transcript.json"));
    }

    public void Save()
    {
        Directory.CreateDirectory(_sessionsDirectory);
        File.WriteAllText(_file, JsonSerializer.Serialize(new SessionIndex { Sessions = _records }, Json));
    }

    public string? TitleOf(string id) => Find(id)?.Title;

    private SessionRecord? Find(string id) => _records.FirstOrDefault(record => record.Id == id);

    private string SessionFile(string id) => Path.Combine(_sessionsDirectory, $"{id}.json");

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Delete(path);
            }
        }
        catch
        {
            // 删除失败忽略
        }
    }

    private sealed class SessionIndex
    {
        public List<SessionRecord> Sessions { get; set; } = [];
    }
}
