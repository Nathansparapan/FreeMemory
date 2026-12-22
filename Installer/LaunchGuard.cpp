#include "LaunchContext.h"
#include <msi.h>
#include <msiquery.h>
#include <sddl.h>
#include <shlobj.h>
#include <tlhelp32.h>
#include <wtsapi32.h>
#include <vector>
#include <optional>

using namespace FreeMemoryLaunch;

namespace
{
    constexpr wchar_t ContextProperty[] = L"FreeMemoryLaunchContext";

    struct Handle
    {
        HANDLE value = nullptr;
        ~Handle() { if (value && value != INVALID_HANDLE_VALUE) CloseHandle(value); }
        Handle() = default;
        explicit Handle(HANDLE handle) : value(handle) {}
        Handle(const Handle&) = delete;
        Handle& operator=(const Handle&) = delete;
        explicit operator bool() const { return value && value != INVALID_HANDLE_VALUE; }
    };

    void Log(MSIHANDLE installer, const wchar_t* message)
    {
        MSIHANDLE record = MsiCreateRecord(1);
        if (record)
        {
            MsiRecordSetStringW(record, 0, L"FreeMemory: [1]");
            MsiRecordSetStringW(record, 1, message);
            MsiProcessMessage(installer, INSTALLMESSAGE_INFO, record);
            MsiCloseHandle(record);
        }
    }

    std::wstring Property(MSIHANDLE installer, const wchar_t* name)
    {
        wchar_t buffer[1024]{};
        DWORD size = ARRAYSIZE(buffer);
        return MsiGetPropertyW(installer, name, buffer, &size) == ERROR_SUCCESS
            ? std::wstring(buffer, size) : L"";
    }

    bool InteractiveInstall(MSIHANDLE installer)
    {
        std::wstring remove = Property(installer, L"REMOVE");
        INSTALLSTATE current, requested;
        bool monitorSelected = MsiGetFeatureStateW(installer, L"Monitor", &current, &requested) == ERROR_SUCCESS &&
            requested == INSTALLSTATE_LOCAL;
        return Property(installer, L"UILevel") == L"5" && Property(installer, L"Installed").empty() &&
            (remove.empty() || _wcsicmp(remove.c_str(), L"CacheService") == 0) && monitorSelected &&
            Property(installer, L"REINSTALL").empty() &&
            Property(installer, L"RESUME").empty() && Property(installer, L"AFTERREBOOT").empty() &&
            !MsiGetMode(installer, MSIRUNMODE_ADMIN) && !MsiGetMode(installer, MSIRUNMODE_ADVERTISE) &&
            !MsiGetMode(installer, MSIRUNMODE_ROLLBACK) && !MsiGetMode(installer, MSIRUNMODE_REBOOTATEND) &&
            !MsiGetMode(installer, MSIRUNMODE_REBOOTNOW);
    }

    template<typename T>
    bool ReadToken(HANDLE token, TOKEN_INFORMATION_CLASS type, T& information)
    {
        DWORD size = 0;
        return GetTokenInformation(token, type, &information, sizeof(T), &size) != FALSE;
    }

    std::vector<BYTE> ReadVariableToken(HANDLE token, TOKEN_INFORMATION_CLASS type)
    {
        DWORD size = 0;
        GetTokenInformation(token, type, nullptr, 0, &size);
        if (!size || size > 131072) return {};
        std::vector<BYTE> buffer(size);
        if (!GetTokenInformation(token, type, buffer.data(), size, &size)) return {};
        return buffer;
    }

    bool EnabledGroup(const TOKEN_GROUPS* groups, WELL_KNOWN_SID_TYPE type)
    {
        for (DWORD index = 0; index < groups->GroupCount; index++)
        {
            const SID_AND_ATTRIBUTES& group = groups->Groups[index];
            if ((group.Attributes & SE_GROUP_ENABLED) && !(group.Attributes & SE_GROUP_USE_FOR_DENY_ONLY) &&
                IsWellKnownSid(group.Sid, type)) return true;
        }
        return false;
    }

    std::optional<Context> ReadContext(HANDLE token)
    {
        TOKEN_ELEVATION elevation{};
        TOKEN_ELEVATION_TYPE elevationType{};
        TOKEN_STATISTICS statistics{};
        DWORD session = 0;
        DWORD appContainer = 0;
        if (!ReadToken(token, TokenElevation, elevation) || !ReadToken(token, TokenElevationType, elevationType) ||
            !ReadToken(token, TokenStatistics, statistics) || !ReadToken(token, TokenSessionId, session) ||
            !ReadToken(token, TokenIsAppContainer, appContainer) || appContainer) return std::nullopt;

        auto userBuffer = ReadVariableToken(token, TokenUser);
        auto groupBuffer = ReadVariableToken(token, TokenGroups);
        auto integrityBuffer = ReadVariableToken(token, TokenIntegrityLevel);
        if (userBuffer.empty() || groupBuffer.empty() || integrityBuffer.empty()) return std::nullopt;
        const auto* user = reinterpret_cast<const TOKEN_USER*>(userBuffer.data());
        const auto* groups = reinterpret_cast<const TOKEN_GROUPS*>(groupBuffer.data());
        const auto* integrity = reinterpret_cast<const TOKEN_MANDATORY_LABEL*>(integrityBuffer.data());
        if (!IsValidSid(user->User.Sid) || !IsValidSid(integrity->Label.Sid) ||
            !*GetSidSubAuthorityCount(integrity->Label.Sid)) return std::nullopt;

        LPWSTR sid = nullptr;
        if (!ConvertSidToStringSidW(user->User.Sid, &sid)) return std::nullopt;
        Context result;
        result.sid = sid;
        LocalFree(sid);
        result.session = session;
        result.logon = statistics.AuthenticationId;
        result.integrity = *GetSidSubAuthority(integrity->Label.Sid, *GetSidSubAuthorityCount(integrity->Label.Sid) - 1);
        result.elevated = elevation.TokenIsElevated != 0;
        result.fullElevation = elevationType == TokenElevationTypeFull;
        result.interactive = EnabledGroup(groups, WinInteractiveSid);
        result.network = EnabledGroup(groups, WinNetworkSid);
        result.administrator = EnabledGroup(groups, WinBuiltinAdministratorsSid);
        result.systemAccount = IsWellKnownSid(user->User.Sid, WinLocalSystemSid) ||
            IsWellKnownSid(user->User.Sid, WinLocalServiceSid) || IsWellKnownSid(user->User.Sid, WinNetworkServiceSid) ||
            IsWellKnownSid(user->User.Sid, WinAnonymousSid);
        return result;
    }

    std::optional<Context> CurrentContext()
    {
        Handle primary;
        if (!OpenProcessToken(GetCurrentProcess(), TOKEN_QUERY, &primary.value)) return std::nullopt;
        auto current = ReadContext(primary.value);
        if (!current || !IsOrdinaryInteractive(*current)) return std::nullopt;
        Handle impersonation;
        if (OpenThreadToken(GetCurrentThread(), TOKEN_QUERY, TRUE, &impersonation.value))
        {
            auto thread = ReadContext(impersonation.value);
            if (!thread || !IsOrdinaryInteractive(*thread) || !SameLogon(*current, *thread)) return std::nullopt;
        }
        else if (GetLastError() != ERROR_NO_TOKEN) return std::nullopt;
        return current;
    }

    std::optional<Context> ShellContext()
    {
        HWND shell = GetShellWindow();
        DWORD pid = 0;
        if (!shell || !GetWindowThreadProcessId(shell, &pid) || !pid) return std::nullopt;
        Handle process(OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid));
        Handle token;
        if (!process || !OpenProcessToken(process.value, TOKEN_QUERY, &token.value)) return std::nullopt;
        return ReadContext(token.value);
    }

    bool ActiveSession(DWORD session)
    {
        LPWSTR buffer = nullptr;
        DWORD bytes = 0;
        if (!WTSQuerySessionInformationW(WTS_CURRENT_SERVER_HANDLE, session, WTSConnectState, &buffer, &bytes)) return false;
        bool active = buffer && bytes >= sizeof(WTS_CONNECTSTATE_CLASS) &&
            *reinterpret_cast<WTS_CONNECTSTATE_CLASS*>(buffer) == WTSActive;
        WTSFreeMemory(buffer);
        return active;
    }

    // Also recognizes older versions which predate the in-app single-instance lock.
    bool AlreadyRunning(DWORD session)
    {
        Handle snapshot(CreateToolhelp32Snapshot(TH32CS_SNAPPROCESS, 0));
        if (!snapshot) return true;
        PROCESSENTRY32W process{};
        process.dwSize = sizeof(process);
        if (!Process32FirstW(snapshot.value, &process)) return true;
        do
        {
            if (_wcsicmp(process.szExeFile, L"FreeMemory.exe") == 0)
            {
                DWORD processSession = 0;
                if (!ProcessIdToSessionId(process.th32ProcessID, &processSession) || processSession == session) return true;
            }
        } while (Process32NextW(snapshot.value, &process));
        return GetLastError() != ERROR_NO_MORE_FILES;
    }

    std::optional<std::wstring> InstalledExecutable(MSIHANDLE installer)
    {
        INSTALLSTATE current, requested;
        if (MsiGetFeatureStateW(installer, L"Monitor", &current, &requested) != ERROR_SUCCESS ||
            requested != INSTALLSTATE_LOCAL) return std::nullopt;
        PWSTR root = nullptr;
        if (FAILED(SHGetKnownFolderPath(FOLDERID_ProgramFilesX64, KF_FLAG_DEFAULT, nullptr, &root))) return std::nullopt;
        std::wstring directory = std::wstring(root) + L"\\FreeMemory\\";
        CoTaskMemFree(root);
        wchar_t target[1024]{};
        DWORD size = ARRAYSIZE(target);
        if (MsiGetTargetPathW(installer, L"InstallFolder", target, &size) != ERROR_SUCCESS ||
            _wcsicmp(directory.c_str(), target) != 0) return std::nullopt;
        std::wstring executable = directory + L"FreeMemory.exe";
        DWORD directoryAttributes = GetFileAttributesW(directory.substr(0, directory.size() - 1).c_str());
        DWORD fileAttributes = GetFileAttributesW(executable.c_str());
        if (directoryAttributes == INVALID_FILE_ATTRIBUTES || !(directoryAttributes & FILE_ATTRIBUTE_DIRECTORY) ||
            (directoryAttributes & FILE_ATTRIBUTE_REPARSE_POINT) || fileAttributes == INVALID_FILE_ATTRIBUTES ||
            (fileAttributes & (FILE_ATTRIBUTE_DIRECTORY | FILE_ATTRIBUTE_REPARSE_POINT))) return std::nullopt;
        return executable;
    }
}

extern "C" __declspec(dllexport) UINT __stdcall CaptureOriginalContext(MSIHANDLE installer)
{
    MsiSetPropertyW(installer, ContextProperty, L"");
    try
    {
        auto original = CurrentContext();
        auto shell = ShellContext();
        if (InteractiveInstall(installer) && original && shell && IsOrdinaryInteractive(*shell) &&
            SameLogon(*original, *shell) && ActiveSession(original->session))
        {
            if (MsiSetPropertyW(installer, ContextProperty, Fingerprint(*original).c_str()) == ERROR_SUCCESS)
                Log(installer, L"Original non-elevated interactive logon captured.");
            else Log(installer, L"Post-install launch skipped: context could not be recorded.");
        }
        else Log(installer, L"Post-install launch skipped: original user context could not be verified.");
    }
    catch (...) { Log(installer, L"Post-install launch skipped: context inspection failed."); }
    return ERROR_SUCCESS;
}

extern "C" __declspec(dllexport) UINT __stdcall LaunchInstalledMonitor(MSIHANDLE installer)
{
    try
    {
        std::wstring original = Property(installer, ContextProperty);
        MsiSetPropertyW(installer, ContextProperty, L"");
        auto current = CurrentContext();
        auto shell = ShellContext();
        if (!current || !shell || !MayLaunch(original, *current, *shell, InteractiveInstall(installer),
            ActiveSession(current->session), AlreadyRunning(current->session)))
        {
            Log(installer, L"Post-install launch skipped: context differs, is unavailable, or FreeMemory is already running.");
            return ERROR_SUCCESS;
        }
        auto executable = InstalledExecutable(installer);
        if (!executable)
        {
            Log(installer, L"Post-install launch skipped: installed monitor path could not be verified.");
            return ERROR_SUCCESS;
        }
        // CreateProcess inherits the verified primary token. No elevation verb,
        // token substitution, credentials, scheduling, or shell fallback is used.
        std::wstring command = L"\"" + *executable + L"\" --pos-instalacao";
        STARTUPINFOW startup{};
        startup.cb = sizeof(startup);
        PROCESS_INFORMATION child{};
        const auto directory = executable->substr(0, executable->find_last_of(L'\\'));
        if (CreateProcessW(executable->c_str(), command.data(), nullptr, nullptr, FALSE, 0,
            nullptr, directory.c_str(), &startup, &child))
        {
            CloseHandle(child.hThread);
            CloseHandle(child.hProcess);
            Log(installer, L"FreeMemory tray launch requested in the verified original user session.");
        }
        else Log(installer, L"Post-install launch skipped: CreateProcess failed.");
    }
    catch (...) { Log(installer, L"Post-install launch skipped: verification failed."); }
    return ERROR_SUCCESS;
}
