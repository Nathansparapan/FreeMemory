#include "../Installer/LaunchContext.h"
#include <iostream>
#include <stdexcept>

using namespace FreeMemoryLaunch;

void Require(bool condition, const char* message)
{
    if (!condition) throw std::runtime_error(message);
}

int main()
{
    Context ordinary;
    ordinary.sid = L"S-1-5-21-111-222-333-1001";
    ordinary.session = 2;
    ordinary.logon = {123, 456};
    ordinary.integrity = SECURITY_MANDATORY_MEDIUM_RID;
    ordinary.elevated = ordinary.fullElevation = ordinary.network = ordinary.administrator = ordinary.systemAccount = false;
    ordinary.interactive = true;
    auto original = Fingerprint(ordinary);
    Require(MayLaunch(original, ordinary, ordinary, true, true, false), "Ordinary original user rejected.");
    auto elevated = ordinary;
    elevated.elevated = true;
    Require(!MayLaunch(original, elevated, ordinary, true, true, false), "Elevated token accepted.");
    elevated = ordinary;
    elevated.integrity = SECURITY_MANDATORY_HIGH_RID;
    Require(!MayLaunch(original, elevated, ordinary, true, true, false), "High integrity token accepted.");
    auto administrator = ordinary;
    administrator.administrator = true;
    Require(!MayLaunch(original, administrator, ordinary, true, true, false), "Enabled administrator group accepted.");
    auto other = ordinary;
    other.sid = L"S-1-5-21-111-222-333-1002";
    Require(!MayLaunch(original, other, ordinary, true, true, false), "Other user accepted.");
    other = ordinary;
    other.logon.LowPart++;
    Require(!MayLaunch(original, other, other, true, true, false), "Different logon accepted.");
    other = ordinary;
    other.session++;
    Require(!MayLaunch(original, other, ordinary, true, true, false), "Different session accepted.");
    other = ordinary;
    other.systemAccount = true;
    Require(!MayLaunch(original, other, ordinary, true, true, false), "System/service account accepted.");
    other = ordinary;
    other.network = true;
    Require(!MayLaunch(original, other, ordinary, true, true, false), "Network context accepted.");
    Require(!MayLaunch(original, ordinary, elevated, true, true, false), "Elevated shell accepted.");
    std::cout << "OK: original user and logon, medium integrity, same active session; elevated, system and mismatched contexts denied\n";
    Require(!MayLaunch(L"", ordinary, ordinary, true, true, false), "Missing original context accepted.");
    Require(!MayLaunch(original, ordinary, ordinary, false, true, false), "Noninteractive/maintenance install accepted.");
    Require(!MayLaunch(original, ordinary, ordinary, true, false, false), "Inactive session accepted.");
    Require(!MayLaunch(original, ordinary, ordinary, true, true, true), "Existing instance accepted.");
    std::cout << "OK: missing context, noninteractive install, inactive session and existing process all skip launch\n";
}
