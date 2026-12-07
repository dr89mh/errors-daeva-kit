namespace DaevaKit.Kit;

/// <summary>
/// The data folders come from the former single apps, which used German file and folder names. The kit uses English
/// names; this moves the old ones over once, at the first start of a module.
/// </summary>
public static class KitFiles
{
    /// <summary>Renames each old file or folder below <paramref name="root"/> unless the new one exists already.</summary>
    public static void MoveOld(string root, params (string Old, string New)[] names)
    {
        foreach (var (old, now) in names)
        {
            var from = Path.Combine(root, old);
            var to = Path.Combine(root, now);
            try
            {
                if (File.Exists(from) && !File.Exists(to) && !Directory.Exists(to)) File.Move(from, to);
                else if (Directory.Exists(from) && !Directory.Exists(to) && !File.Exists(to)) Directory.Move(from, to);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // in use (e.g. by an old single app that still runs): keep the old name, try again next start
            }
        }
    }
}
