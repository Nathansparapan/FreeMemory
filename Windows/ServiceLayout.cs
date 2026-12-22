using System.Security.AccessControl;
using System.Security.Principal;

namespace FreeMemory;

public static class ServiceLayout
{
    public const string Name = "FreeMemoryCache";
    public const string PipeName = "FreeMemory.CacheService.v1";
    public const string ServiceSid = "S-1-5-80-3749799093-652020150-267598019-2604110233-2036380277";
    public const string InteractiveUserSid = "S-1-5-4";
    public static string InstallRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "FreeMemory");
    public static string ServiceDirectory => Path.Combine(InstallRoot, "Service");
    public static string ServiceExecutable => Path.Combine(ServiceDirectory, "FreeMemory.CacheService.exe");
    public static string AuthorizationFile => Path.Combine(ServiceDirectory, "authorized.sid");
    public static string StateDirectory => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "FreeMemoryCache");
    public static string StateFile => Path.Combine(StateDirectory, "cooldown.txt");

    public static bool TryReadAuthorizedSid(out string sid)
    {
        sid = "";
        try
        {
            if (!IsProtected(new DirectoryInfo(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles))) ||
                !IsProtected(new DirectoryInfo(InstallRoot)) ||
                !IsProtectedTree(new DirectoryInfo(ServiceDirectory)) ||
                !File.Exists(ServiceExecutable) || !File.Exists(AuthorizationFile))
                return false;

            var info = new FileInfo(AuthorizationFile);
            if (info.Length is <= 0 or > 128) return false;
            string text = File.ReadAllText(AuthorizationFile).Trim();
            var parsed = new SecurityIdentifier(text);
            bool localOrDomain = parsed.IsAccountSid() &&
                uint.TryParse(text[(text.LastIndexOf('-') + 1)..], out uint rid) && rid >= 1000;
            // Windows cloud-backed user accounts have an S-1-12-1 SID.
            // Authorization always compares the exact authenticated user SID.
            bool cloudAccount = text.StartsWith("S-1-12-1-", StringComparison.Ordinal) &&
                text.Split('-').Length == 8;
            if (parsed.Value != text || !(localOrDomain || cloudAccount || text == InteractiveUserSid))
                return false;
            sid = parsed.Value;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    public static bool IsAuthorizedAccount(WindowsIdentity identity, string authorizationSid)
    {
        string? userSid = identity.User?.Value;
        if (userSid is null || identity.IsSystem || identity.IsAnonymous ||
            userSid is "S-1-5-19" or "S-1-5-20")
            return false;

        var principal = new WindowsPrincipal(identity);
        return principal.IsInRole(new SecurityIdentifier(InteractiveUserSid)) &&
            !principal.IsInRole(new SecurityIdentifier("S-1-5-2")) &&
            (authorizationSid == InteractiveUserSid || authorizationSid == userSid);
    }

    private static bool IsProtectedTree(DirectoryInfo directory)
    {
        if (!IsProtected(directory)) return false;
        foreach (var item in directory.EnumerateFileSystemInfos())
        {
            if (item is DirectoryInfo child)
            {
                if (!IsProtectedTree(child)) return false;
            }
            else if (item is not FileInfo file || !IsProtected(file))
                return false;
        }
        return true;
    }

    public static bool StateIsProtected()
    {
        try
        {
            var root = new DirectoryInfo(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData));
            return !root.Attributes.HasFlag(FileAttributes.ReparsePoint) &&
                IsProtected(new DirectoryInfo(StateDirectory)) &&
                IsProtected(new FileInfo(StateFile), ServiceSid);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private const FileSystemRights WriteRights = FileSystemRights.WriteData | FileSystemRights.AppendData |
        FileSystemRights.WriteExtendedAttributes | FileSystemRights.WriteAttributes | FileSystemRights.Delete |
        FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership |
        (FileSystemRights)0x50000000;

    private static bool IsProtected(FileSystemInfo item, string? allowedWriter = null)
    {
        if (!item.Exists || item.Attributes.HasFlag(FileAttributes.ReparsePoint)) return false;
        const AccessControlSections sections = AccessControlSections.Access | AccessControlSections.Owner;
        FileSystemSecurity security = item switch
        {
            DirectoryInfo directory => directory.GetAccessControl(sections),
            FileInfo file => file.GetAccessControl(sections),
            _ => throw new ArgumentException("Objeto de instalação inválido.")
        };
        if (security.GetOwner(typeof(SecurityIdentifier)) is not SecurityIdentifier owner || !Trusted(owner.Value))
            return false;
        var descriptor = new RawSecurityDescriptor(security.GetSecurityDescriptorBinaryForm(), 0);
        if (descriptor.DiscretionaryAcl is null) return false;
        foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            if (rule.AccessControlType != AccessControlType.Allow ||
                rule.PropagationFlags.HasFlag(PropagationFlags.InheritOnly))
                continue;
            if (rule.IdentityReference is not SecurityIdentifier trustee) return false;
            if ((rule.FileSystemRights & WriteRights) != 0 && !Trusted(trustee.Value))
            {
                if (trustee.Value != allowedWriter ||
                    (rule.FileSystemRights & (FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership |
                        FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles)) != 0)
                    return false;
            }
        }
        return true;
    }

    private static bool Trusted(string sid) => sid is
        "S-1-5-18" or "S-1-5-32-544" or "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";
}
