#define _WIN32_WINNT 0x0A00
#include <windows.h>
#include <devpropdef.h>
#include "../../third_party/parsec-vdd/parsec-vdd.h"
#include <vector>
using namespace parsec_vdd;
#define API extern "C" __declspec(dllexport)
static_assert(sizeof(void*) == 8, "ScreenDeck requires x64");

API int sd_status() { return QueryDeviceStatus(&VDD_CLASS_GUID, VDD_HARDWARE_ID); }
API HANDLE sd_open() { return OpenDeviceHandle(&VDD_ADAPTER_GUID); }
API void sd_close(HANDLE h) { CloseDeviceHandle(h); }
API int sd_version(HANDLE h) { return VddVersion(h); }
API int sd_add(HANDLE h) { return VddAddDisplay(h); }
API int sd_ping(HANDLE h) { return VddIoControl(h, VDD_IOCTL_UPDATE, nullptr, 0) != MAXDWORD; }
API int sd_remove(HANDLE h, int id) {
    if (id < 0 || id > 65535) return 0;
    UINT16 be = static_cast<UINT16>((id << 8) | (id >> 8));
    auto ok = VddIoControl(h, VDD_IOCTL_REMOVE, &be, sizeof be) != MAXDWORD;
    VddUpdate(h);
    return ok;
}

using Report = void (*)(const wchar_t*, const wchar_t*, const wchar_t*, int, int,
                        UINT32, UINT32, UINT32, UINT32, UINT32);
API LONG sd_paths(Report report) noexcept {
    try {
        for (int retry = 0; retry < 5; ++retry) {
            UINT32 n = 0, m = 0;
            LONG rc = GetDisplayConfigBufferSizes(QDC_ONLY_ACTIVE_PATHS, &n, &m);
            if (rc) return rc;
            std::vector<DISPLAYCONFIG_PATH_INFO> paths(n);
            std::vector<DISPLAYCONFIG_MODE_INFO> modes(m);
            rc = QueryDisplayConfig(QDC_ONLY_ACTIVE_PATHS, &n, paths.data(), &m, modes.data(), nullptr);
            if (rc == ERROR_INSUFFICIENT_BUFFER) continue;
            if (rc) return rc;
            for (UINT32 i = 0; i < n; ++i) {
                const auto& s = paths[i].sourceInfo;
                const auto& t = paths[i].targetInfo;
                DISPLAYCONFIG_TARGET_DEVICE_NAME target{};
                target.header = {DISPLAYCONFIG_DEVICE_INFO_GET_TARGET_NAME, sizeof target, t.adapterId, t.id};
                DISPLAYCONFIG_SOURCE_DEVICE_NAME source{};
                source.header = {DISPLAYCONFIG_DEVICE_INFO_GET_SOURCE_NAME, sizeof source, s.adapterId, s.id};
                if ((rc = DisplayConfigGetDeviceInfo(&target.header))) return rc;
                if ((rc = DisplayConfigGetDeviceInfo(&source.header))) return rc;
                if (s.modeInfoIdx >= m || !target.monitorDevicePath[0]) return ERROR_INVALID_DATA;
                auto& mode = modes[s.modeInfoIdx].sourceMode;
                report(target.monitorDevicePath, target.monitorFriendlyDeviceName, source.viewGdiDeviceName,
                       mode.position.x, mode.position.y, mode.width, mode.height,
                       t.refreshRate.Numerator, t.refreshRate.Denominator, t.rotation);
            }
            return ERROR_SUCCESS;
        }
        return ERROR_RETRY;
    } catch (...) { return ERROR_OUTOFMEMORY; }
}


// Present monitors include plugged but disabled outputs, unlike QDC_ONLY_ACTIVE_PATHS.
API LONG sd_parsec_count() {
    static const GUID monitors = {0x4d36e96e,0xe325,0x11ce,{0xbf,0xc1,0x08,0x00,0x2b,0xe1,0x03,0x18}};
    HDEVINFO set = SetupDiGetClassDevsW(&monitors, nullptr, nullptr, DIGCF_PRESENT);
    if (set == INVALID_HANDLE_VALUE) return -1;
    SP_DEVINFO_DATA dev{};
    dev.cbSize = sizeof dev;
    int count = 0;
    for (DWORD i=0; ; ++i) {
        if (!SetupDiEnumDeviceInfo(set, i, &dev)) {
            if (GetLastError() != ERROR_NO_MORE_ITEMS) count = -1;
            break;
        }
        wchar_t id[MAX_DEVICE_ID_LEN]{};
        if (!SetupDiGetDeviceInstanceIdW(set, &dev, id, MAX_DEVICE_ID_LEN, nullptr)) {
            count = -1;
            break;
        }
        if (_wcsnicmp(id, L"DISPLAY\\PSCCDD0\\", 16) == 0) ++count;
    }
    SetupDiDestroyDeviceInfoList(set);
    return count;
}

// The normal .NET launch path inherits other inheritable handles even when
// stdout is redirected. A parent PowerShell pipeline can then wait until stop.
API DWORD sd_start_detached(wchar_t* command, DWORD* pid) {
    wchar_t exe[32768];
    DWORD n = GetModuleFileNameW(nullptr, exe, 32768);
    if (!n || n >= 32768) return ERROR_BAD_PATHNAME;
    STARTUPINFOW si{};
    si.cb = sizeof(si);
    PROCESS_INFORMATION pi{};
    if (!CreateProcessW(exe, command, nullptr, nullptr, FALSE, CREATE_NO_WINDOW,
                        nullptr, nullptr, &si, &pi))
        return GetLastError();
    *pid = pi.dwProcessId;
    CloseHandle(pi.hThread);
    CloseHandle(pi.hProcess);
    return ERROR_SUCCESS;
}
