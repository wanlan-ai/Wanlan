using System.IO;
using System.Text.Json;
using Microsoft.Agents.AI;

namespace Wanlan;

/// <summary>把 AgentSession 序列化到 &lt;workdir&gt;/.wanlan/sessions/&lt;id&gt;.json，支持跨进程恢复。</summary>
public sealed class SessionStore(AIAgent agent, string workspaceRoot)
{
    private readonly string _directory = WorkspaceLayout.SessionsDirectory(workspaceRoot);

    public string CurrentId { get; private set; } = string.Empty;

    public string CurrentPath => WorkspaceLayout.SessionFile(workspaceRoot, CurrentId);

    public async Task<AgentSession> CreateNewAsync(string? id = null, CancellationToken cancellationToken = default)
    {
        CurrentId = string.IsNullOrWhiteSpace(id)
            ? DateTime.Now.ToString("yyyyMMdd-HHmmss")
            : id.Trim();

        var session = await agent.CreateSessionAsync(cancellationToken);
        await SaveAsync(session, cancellationToken);
        return session;
    }

    public async Task<AgentSession?> TryLoadAsync(string id, CancellationToken cancellationToken = default)
    {
        var path = WorkspaceLayout.SessionFile(workspaceRoot, id);
        if (!File.Exists(path))
        {
            return null;
        }

        var json = await File.ReadAllTextAsync(path, cancellationToken);
        using var document = JsonDocument.Parse(json);
        var session = await agent.DeserializeSessionAsync(document.RootElement, cancellationToken: cancellationToken);
        CurrentId = id;
        return session;
    }

    public async Task SaveAsync(AgentSession session, CancellationToken cancellationToken = default)
    {
        Directory.CreateDirectory(_directory);
        var state = await agent.SerializeSessionAsync(session, cancellationToken: cancellationToken);
        var path = CurrentPath;
        var temp = path + ".tmp";
        await File.WriteAllTextAsync(temp, state.GetRawText(), cancellationToken);
        File.Move(temp, path, overwrite: true);
    }

    public IReadOnlyList<(string Id, DateTimeOffset UpdatedAt)> List() =>
        Directory.Exists(_directory)
            ? Directory.EnumerateFiles(_directory, "*.json")
                .Where(path => !path.EndsWith(".transcript.json", StringComparison.OrdinalIgnoreCase))
                .Select(path => (Path.GetFileNameWithoutExtension(path), new DateTimeOffset(File.GetLastWriteTimeUtc(path))))
                .OrderByDescending(entry => entry.Item2)
                .ToList()
            : [];
}
