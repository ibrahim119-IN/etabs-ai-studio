using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace EtabsAiStudio.Core.Replay;

/// <summary>
/// Crash-safe streaming Event Log writer (schema: build-events/1) matching XMindWorks
/// cross-tool replay conventions. Every logged line captures real execution timestamps,
/// actor roles (DXF-CLEAN, GATE-0, ETABS-API, CODE-ENG, QA-AUDIT), exact geometry in meters,
/// and live ETABS outcomes — zero reconstructed or faked data.
/// </summary>
public sealed class EventLogWriter : IDisposable
{
    public const string SchemaVersion = "build-events/1";

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        WriteIndented = false
    };

    private readonly string _path;
    private readonly string _runName;
    private readonly Stopwatch _runClock = new();
    private readonly Stopwatch _phaseClock = new();
    private readonly List<string> _buffer = new();
    private readonly object _lock = new();
    private int _seq;
    private string _currentPhase = "";
    private int _phaseCreated;
    private int _phaseFailed;
    private int _totalCreated;
    private int _totalFailed;
    private bool _disposed;

    public string FilePath => _path;
    public int SequenceCount => _seq;

    private EventLogWriter(string path, string runName, int startSeq, DateTime? startUtc)
    {
        _path = Path.GetFullPath(path);
        _runName = string.IsNullOrWhiteSpace(runName) ? "etabs-ai-studio-run" : runName;
        _seq = startSeq;
        _runClock.Start();
    }

    public static EventLogWriter? Open(
        string? path,
        string runName = "etabs-ai-studio-run",
        string? targetEdb = null,
        string? etabsVersion = null,
        bool append = true)
    {
        if (string.IsNullOrWhiteSpace(path)) return null;
        try
        {
            string full = Path.GetFullPath(path);
            string? dir = Path.GetDirectoryName(full);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

            int existingSeq = 0;
            if (append && File.Exists(full))
            {
                existingSeq = File.ReadLines(full, Encoding.UTF8).Count(l => !string.IsNullOrWhiteSpace(l));
            }
            else if (File.Exists(full))
            {
                File.Delete(full);
            }

            var writer = new EventLogWriter(full, runName, existingSeq, null);
            if (existingSeq == 0)
            {
                writer.EmitRaw(new Dictionary<string, object?>
                {
                    ["action"] = "run_start",
                    ["schema"] = SchemaVersion,
                    ["units"] = "m",
                    ["target"] = string.IsNullOrWhiteSpace(targetEdb) ? null : Path.GetFileName(targetEdb),
                    ["etabs"] = string.IsNullOrWhiteSpace(etabsVersion) ? "CSI ETABS" : etabsVersion
                });
                writer.Flush();
            }
            return writer;
        }
        catch
        {
            return null;
        }
    }

    public void PhaseStart(string phase, string actor, string? level = null)
    {
        _currentPhase = phase;
        _phaseCreated = 0;
        _phaseFailed = 0;
        _phaseClock.Restart();
        EmitRaw(new Dictionary<string, object?>
        {
            ["action"] = "phase_start",
            ["phase"] = phase,
            ["actor"] = actor,
            ["level"] = level
        });
    }

    public void PhaseEnd(string status = "Committed", string? note = null)
    {
        _phaseClock.Stop();
        EmitRaw(new Dictionary<string, object?>
        {
            ["action"] = "phase_end",
            ["phase"] = _currentPhase,
            ["status"] = status,
            ["created"] = _phaseCreated,
            ["failed"] = _phaseFailed,
            ["seconds"] = Math.Round(_phaseClock.Elapsed.TotalSeconds, 4),
            ["note"] = note
        });
        Flush();
    }

    public void Created(
        string kind,
        string actor,
        string level,
        string id,
        object? geom,
        string? section = null,
        Dictionary<string, object?>? extra = null)
    {
        _phaseCreated++;
        _totalCreated++;
        var rec = new Dictionary<string, object?>
        {
            ["action"] = "created",
            ["phase"] = _currentPhase,
            ["actor"] = actor,
            ["kind"] = kind,
            ["level"] = level,
            ["id"] = id,
            ["section"] = section,
            ["geom"] = geom,
            ["alive"] = true
        };
        if (extra != null)
        {
            foreach (var kv in extra) rec[kv.Key] = kv.Value;
        }
        EmitRaw(rec);
    }

    public void Modified(
        string kind,
        string actor,
        string level,
        string id,
        string oldSection,
        string newSection,
        object? geom = null)
    {
        EmitRaw(new Dictionary<string, object?>
        {
            ["action"] = "modified",
            ["phase"] = _currentPhase,
            ["actor"] = actor,
            ["kind"] = kind,
            ["level"] = level,
            ["id"] = id,
            ["old_section"] = oldSection,
            ["section"] = newSection,
            ["geom"] = geom
        });
    }

    public void Check(string checkId, bool passed, string actor, string level, string message, string? entities = null, bool isWarning = false)
    {
        string act = passed ? "check_pass" : (isWarning ? "check_warn" : "check_fail");
        if (!passed && !isWarning)
        {
            _phaseFailed++;
            _totalFailed++;
        }
        EmitRaw(new Dictionary<string, object?>
        {
            ["action"] = act,
            ["phase"] = _currentPhase,
            ["actor"] = actor,
            ["kind"] = "check",
            ["level"] = level,
            ["check_id"] = checkId,
            ["entities"] = entities,
            ["message"] = message
        });
    }

    public void Chat(string from, string to, string text, string? tag = null, string? level = null)
    {
        EmitRaw(new Dictionary<string, object?>
        {
            ["action"] = "note",
            ["phase"] = _currentPhase,
            ["actor"] = from,
            ["to"] = to,
            ["kind"] = "chat",
            ["level"] = level,
            ["tag"] = tag,
            ["text"] = text
        });
    }

    public void RunEnd(string status, string? savedFile = null, Dictionary<string, object?>? metrics = null)
    {
        var rec = new Dictionary<string, object?>
        {
            ["action"] = "run_end",
            ["status"] = status,
            ["created"] = _totalCreated,
            ["failed"] = _totalFailed,
            ["saved"] = string.IsNullOrWhiteSpace(savedFile) ? null : Path.GetFileName(savedFile)
        };
        if (metrics != null)
        {
            foreach (var kv in metrics) rec[kv.Key] = kv.Value;
        }
        EmitRaw(rec);
        Flush();
    }

    // Compact geometry helpers (meters)
    public static object GeomLine(double x1, double y1, double x2, double y2, double? w = null, double? d = null)
        => new { type = "line", p0 = new[] { R(x1), R(y1) }, p1 = new[] { R(x2), R(y2) }, w = w.HasValue ? R(w.Value) : (double?)null, d = d.HasValue ? R(d.Value) : (double?)null };

    public static object GeomPoint(double x, double y, double w, double d, double ang = 0.0)
        => new { type = "point", p = new[] { R(x), R(y) }, w = R(w), d = R(d), rot = R(ang, 1) };

    public static object GeomPolygon(IEnumerable<double[]> pts)
        => new { type = "polygon", pts = pts.Select(p => new[] { R(p[0]), R(p[1]) }).ToArray() };

    private static double R(double v, int digits = 3) => Math.Round(v, digits);

    private void EmitRaw(Dictionary<string, object?> payload)
    {
        try
        {
            lock (_lock)
            {
                _seq++;
                var ordered = new Dictionary<string, object?>
                {
                    ["seq"] = _seq,
                    ["t"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture),
                    ["t_rel"] = Math.Round(_runClock.Elapsed.TotalSeconds, 4),
                    ["run"] = _runName
                };
                foreach (var kv in payload)
                {
                    if (kv.Value != null) ordered[kv.Key] = kv.Value;
                }
                _buffer.Add(JsonSerializer.Serialize(ordered, JsonOpts));
            }
        }
        catch { /* Logger must never break structural modeling */ }
    }

    public void Flush()
    {
        try
        {
            lock (_lock)
            {
                if (_buffer.Count == 0) return;
                File.AppendAllText(_path, string.Join("\n", _buffer) + "\n", new UTF8Encoding(false));
                _buffer.Clear();
            }
        }
        catch { /* ignore IO race */ }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Flush();
    }
}
