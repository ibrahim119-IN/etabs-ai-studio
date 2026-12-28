using ETABSv1;

namespace EtabsAiStudio.Etabs;

/// <summary>
/// Safe CSI ETABS COM session lifecycle manager.
/// Attaches to an already-running ETABS instance or starts a fresh one cleanly,
/// and NEVER closes a user's pre-existing ETABS session on Dispose.
/// </summary>
public sealed class EtabsSession : IDisposable
{
    public cOAPI EtabsObject { get; }
    public cSapModel SapModel { get; }
    public bool StartedByUs { get; }
    public bool KeepOpenOnDispose { get; set; }
    public string ProgramVersion { get; }

    private EtabsSession(cOAPI etabs, bool startedByUs)
    {
        EtabsObject = etabs;
        SapModel = etabs.SapModel;
        StartedByUs = startedByUs;

        string ver = "";
        double verNum = 0;
        try { SapModel.GetVersion(ref ver, ref verNum); } catch { }
        ProgramVersion = string.IsNullOrWhiteSpace(ver) ? "ETABS" : $"ETABS {ver}";
    }

    public static EtabsSession AttachOrStart(bool preferAttach = true, bool keepOpen = false)
    {
        EtabsResolver.Register();
        cHelper helper = new Helper();
        cOAPI? etabs = null;
        bool started = false;

        if (preferAttach)
        {
            try { etabs = helper.GetObject("CSI.ETABS.API.ETABSObject"); }
            catch { etabs = null; }
        }

        if (etabs == null)
        {
            etabs = helper.CreateObjectProgID("CSI.ETABS.API.ETABSObject")
                ?? throw new InvalidOperationException("Could not create CSI.ETABS.API.ETABSObject. Ensure ETABS is installed.");
            int ret = etabs.ApplicationStart();
            if (ret != 0) throw new InvalidOperationException($"ETABS ApplicationStart failed with code {ret}.");
            Thread.Sleep(2500);
            started = true;
        }

        var session = new EtabsSession(etabs, started) { KeepOpenOnDispose = keepOpen };
        session.SapModel.SetPresentUnits(eUnits.kN_m_C);
        return session;
    }

    public static (bool IsRunning, string? ActiveModelPath, string? Version) ProbeRunningInstance()
    {
        EtabsResolver.Register();
        try
        {
            cHelper helper = new Helper();
            cOAPI? etabs = helper.GetObject("CSI.ETABS.API.ETABSObject");
            if (etabs == null) return (false, null, null);
            var sap = etabs.SapModel;
            string fn = sap.GetModelFilename(true);
            string ver = ""; double vNum = 0;
            sap.GetVersion(ref ver, ref vNum);
            return (true, fn, ver);
        }
        catch
        {
            return (false, null, null);
        }
    }

    public static List<Dictionary<string, string>> GetTableRows(cSapModel sap, string tableKey)
    {
        int ver = 0;
        string[] fields = Array.Empty<string>();
        int nRec = 0;
        string[] data = Array.Empty<string>();
        string[] empty = Array.Empty<string>();
        int ret = sap.DatabaseTables.GetTableForDisplayArray(tableKey, ref empty, "", ref ver, ref fields, ref nRec, ref data);
        var rows = new List<Dictionary<string, string>>();
        if (ret != 0 || nRec <= 0 || fields == null || fields.Length == 0 || data == null) return rows;

        int nc = fields.Length;
        for (int i = 0; i < nRec; i++)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int j = 0; j < nc; j++)
            {
                string? key = fields[j];
                if (string.IsNullOrWhiteSpace(key)) continue;
                int idx = i * nc + j;
                dict[key] = (idx < data.Length ? data[idx] : null) ?? "";
            }
            rows.Add(dict);
        }
        return rows;
    }

    public static (int Fatal, int Errors, int Warnings, string Log) ApplyTableArray(
        cSapModel sap, string tableKey, string[] fields, int numRecords, string[] data)
    {
        int ver = 1;
        int setRet = sap.DatabaseTables.SetTableForEditingArray(tableKey, ref ver, ref fields, numRecords, ref data);
        if (setRet != 0)
            return (0, 1, 0, $"SetTableForEditingArray('{tableKey}') returned {setRet}");
        int nFat = 0, nErr = 0, nWarn = 0, nInfo = 0;
        string log = "";
        sap.DatabaseTables.ApplyEditedTables(true, ref nFat, ref nErr, ref nWarn, ref nInfo, ref log);
        return (nFat, nErr, nWarn, log);
    }

    public void EnsureModelOpen(string edbPath)
    {
        string full = Path.GetFullPath(edbPath);
        string cur = SapModel.GetModelFilename(true);
        if (!string.Equals(cur, full, StringComparison.OrdinalIgnoreCase))
            SapModel.File.OpenFile(full);
    }

    public void Dispose()
    {
        if (StartedByUs && !KeepOpenOnDispose)
        {
            try { EtabsObject.ApplicationExit(false); } catch { }
        }
    }
}
