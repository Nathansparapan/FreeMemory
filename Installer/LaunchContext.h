#pragma once
#include <windows.h>
#include <string>

namespace FreeMemoryLaunch
{
    struct Context
    {
        std::wstring sid;
        DWORD session = 0;
        LUID logon{};
        DWORD integrity = 0;
        bool elevated = true;
        bool fullElevation = true;
        bool interactive = false;
        bool network = true;
        bool administrator = true;
        bool systemAccount = true;
    };

    inline bool IsOrdinaryInteractive(const Context& context)
    {
        return !context.sid.empty() && context.session != 0 && !context.elevated &&
            !context.fullElevation && context.interactive && !context.network &&
            !context.administrator && !context.systemAccount &&
            context.integrity >= SECURITY_MANDATORY_MEDIUM_RID &&
            context.integrity < SECURITY_MANDATORY_HIGH_RID;
    }

    inline bool SameLogon(const Context& first, const Context& second)
    {
        return first.sid == second.sid && first.session == second.session &&
            first.logon.LowPart == second.logon.LowPart && first.logon.HighPart == second.logon.HighPart;
    }

    inline std::wstring Fingerprint(const Context& context)
    {
        return context.sid + L"|" + std::to_wstring(context.session) + L"|" +
            std::to_wstring(context.logon.HighPart) + L"|" + std::to_wstring(context.logon.LowPart);
    }

    inline bool MayLaunch(const std::wstring& original, const Context& current, const Context& shell,
        bool interactiveInstall, bool activeSession, bool alreadyRunning)
    {
        return interactiveInstall && activeSession && !alreadyRunning && !original.empty() &&
            IsOrdinaryInteractive(current) && IsOrdinaryInteractive(shell) &&
            SameLogon(current, shell) && Fingerprint(current) == original;
    }
}
