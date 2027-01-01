#include <windows.h>
#include <swdevice.h>
#include <dxgi.h>
#include <cstdio>
#include <cwchar>
#pragma comment(lib, "swdevice.lib")
#pragma comment(lib, "dxgi.lib")
#pragma comment(lib, "user32.lib")

#include <conio.h>
#pragma comment(lib, "advapi32.lib")
static bool place(const wchar_t* name, bool left) {
    DEVMODEW mode{};
    mode.dmSize = sizeof(mode);
    if (!EnumDisplaySettingsW(name, ENUM_CURRENT_SETTINGS, &mode)) return false;
    LONG x = left ? -static_cast<LONG>(mode.dmPelsWidth) : GetSystemMetrics(SM_CXSCREEN);
    if (mode.dmPosition.x == x && mode.dmPosition.y == 0) return true;
    mode.dmFields = DM_POSITION;
    mode.dmPosition = { x, 0 };
    return ChangeDisplaySettingsExW(name, &mode, nullptr, CDS_UPDATEREGISTRY, nullptr) == DISP_CHANGE_SUCCESSFUL;
}

static constexpr wchar_t settings[] = L"Software\\m1-desktop";
static bool preferredLeft() {
    DWORD value = 1, size = sizeof(value);
    return RegGetValueW(HKEY_CURRENT_USER, settings, L"Left", RRF_RT_REG_DWORD,
        nullptr, &value, &size) != ERROR_SUCCESS || value != 0;
}

static int chooseSide(int key = 0) {
    bool interactive = key == 0;
    if (interactive) {
        bool left = preferredLeft();
        printf("m1-desktop  |  Current side: %s\n\n[L] Left    [R] Right    [Esc] Cancel\n", left ? "Left" : "Right");

        do { key = _getch(); } while (key != 'i' && key != 'I' && key != 'd' && key != 'D' && key != 'l' && key != 'L' && key != 'r' && key != 'R' && key != 27);
        if (key == 27) return 0;
    }
    DWORD value = (key == 'i' || key == 'I' || key == 'l' || key == 'L');
    if (RegSetKeyValueW(HKEY_CURRENT_USER, settings, L"Left", REG_DWORD, &value, sizeof(value)) != ERROR_SUCCESS) return 1;
    if (GetSystemMetrics(SM_CMONITORS) == 2) {
        DISPLAY_DEVICEW adapter{};
        adapter.cb = sizeof(adapter);
        for (DWORD i = 0; EnumDisplayDevicesW(nullptr, i, &adapter, 0); ++i) {
            if ((adapter.StateFlags & DISPLAY_DEVICE_PRIMARY_DEVICE) || !(adapter.StateFlags & DISPLAY_DEVICE_ATTACHED_TO_DESKTOP)) continue;
            DISPLAY_DEVICEW panel{};
            panel.cb = sizeof(panel);
            if (EnumDisplayDevicesW(adapter.DeviceName, 0, &panel, 0) &&
                (wcsstr(panel.DeviceString, L"VDD") || wcsstr(panel.DeviceID, L"MTT1337"))) {
                if (place(adapter.DeviceName, value != 0)) return 0;
            }
        }
        if (!interactive) return 1;
        puts("Preference saved. Reconnect the iPad to apply it. Press any key to close.");
        _getch();
    }
    return 0;
}

static HANDLE ready;
static HRESULT status = E_FAIL;
static void CALLBACK created(HSWDEVICE, HRESULT hr, void*, PCWSTR) {
    status = hr;
    SetEvent(ready);
}

// ddagrab uses output indices on the default DXGI adapter.
static int secondary() {
    IDXGIFactory1* factory = nullptr;
    if (FAILED(CreateDXGIFactory1(IID_PPV_ARGS(&factory)))) return -1;
    IDXGIAdapter1* adapter = nullptr;
    HRESULT hr = factory->EnumAdapters1(0, &adapter);
    factory->Release();
    if (FAILED(hr)) return -1;
    int result = -1;
    IDXGIOutput* output = nullptr;
    for (UINT i = 0; adapter->EnumOutputs(i, &output) == S_OK; ++i) {
        DXGI_OUTPUT_DESC desc{};
        hr = output->GetDesc(&desc);
        output->Release();
        if (FAILED(hr) || !desc.AttachedToDesktop) continue;
        MONITORINFO info{sizeof(info)};
        if (!GetMonitorInfoW(desc.Monitor, &info) || (info.dwFlags & MONITORINFOF_PRIMARY)) continue;
        RECT r = info.rcMonitor;
        if (r.right-r.left == 1024 && r.bottom-r.top == 768 && place(desc.DeviceName, preferredLeft())) result = i;
    }
    adapter->Release();
    return result;
}

int wmain(int argc, wchar_t** argv) {
    SetProcessDPIAware();
    if (argc == 2 && !wcscmp(argv[1], L"--side")) return chooseSide();
    if (argc == 2 && !wcscmp(argv[1], L"--left")) return chooseSide('L');
    if (argc == 2 && !wcscmp(argv[1], L"--right")) return chooseSide('R');
    if (GetSystemMetrics(SM_CMONITORS) != 1) return 2;
    SW_DEVICE_CREATE_INFO info{};
    info.cbSize = sizeof(info);
    info.pszInstanceId = L"Mini1";
    info.pszzHardwareIds = L"MttVDD\0";
    info.pszzCompatibleIds = L"MttVDD\0";
    info.pszDeviceDescription = L"m1-desktop";
    info.CapabilityFlags = SWDeviceCapabilitiesRemovable | SWDeviceCapabilitiesSilentInstall | SWDeviceCapabilitiesDriverRequired;
    ready = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    HSWDEVICE device{};
    HRESULT hr = SwDeviceCreate(L"M1Desktop", L"HTREE\\ROOT\\0", &info, 0, nullptr, created, nullptr, &device);
    if (FAILED(hr)) {
        fprintf(stderr, "SwDeviceCreate: %08lx\n", hr);
        return 3;
    }
    int index = -1;
    if (WaitForSingleObject(ready, 12000) == WAIT_OBJECT_0 && SUCCEEDED(status)) {
        for (int i = 0; i < 60 && index < 0; ++i) {
            Sleep(250);
            if (i == 10 && GetSystemMetrics(SM_CMONITORS) == 1)
                SetDisplayConfig(0, nullptr, 0, nullptr, SDC_APPLY | SDC_TOPOLOGY_EXTEND);
            if (GetSystemMetrics(SM_CMONITORS) == 2) index = secondary();
        }
    }
    printf("%d\n", index);
    fflush(stdout);
    if (index >= 0) {
        // Keep the software display alive while the sender replaces a lost capture.
        char command[32];
        while (fgets(command, sizeof(command), stdin)) {
            if (GetSystemMetrics(SM_CMONITORS) == 1)
                SetDisplayConfig(0, nullptr, 0, nullptr, SDC_APPLY | SDC_TOPOLOGY_EXTEND);
            printf("%d\n", secondary());
            fflush(stdout);
        }
    }
    SwDeviceClose(device);
    CloseHandle(ready);
    return index >= 0 ? 0 : 4;
}
