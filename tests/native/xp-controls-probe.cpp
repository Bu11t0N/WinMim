// Visual acceptance fixture, launched only in the dedicated test VM.
// Both architectures use the same native controls and explicit comctl32 v6.
#include <windows.h>
#include <commctrl.h>
#include <uxtheme.h>
#include <dwmapi.h>

static HWND button;
static bool clientThemeOnly;
static int dpi;
static decltype(&DwmGetWindowAttribute) getDwmAttribute;

static bool ExecutablePathWithSuffix(wchar_t (&path)[MAX_PATH], PCWSTR suffix) {
    DWORD length = GetModuleFileNameW(nullptr, path, ARRAYSIZE(path));
    if (!length || length >= ARRAYSIZE(path) || length + lstrlenW(suffix) >= ARRAYSIZE(path)) return false;
    lstrcpyW(path + length, suffix);
    return true;
}

static void Report(HWND window, const char* event, bool startup = false) {
    BOOL enabled = FALSE;
    HRESULT nc = E_NOTIMPL;
    if (getDwmAttribute) nc = getDwmAttribute(window, DWMWA_NCRENDERING_ENABLED, &enabled, sizeof(enabled));
    RECT outer{}, client{};
    GetWindowRect(window, &outer);
    GetClientRect(window, &client);
    SYSTEMTIME now{};
    GetSystemTime(&now);

    PCWSTR suffix = L".capture.jsonl";
    if (startup) suffix = clientThemeOnly ? L".client-theme-only.json" : L".json";
    else if (clientThemeOnly) suffix = L".client-theme-only.capture.jsonl";
    wchar_t path[MAX_PATH];
    if (!ExecutablePathWithSuffix(path, suffix)) return;
    auto handle = static_cast<ULONGLONG>(reinterpret_cast<ULONG_PTR>(window));
    char data[1024];
    int length = wsprintfA(data,
        "{\"event\":\"%s\",\"bits\":%u,\"clientThemeOnly\":%d,\"flags\":%lu,\"themeActive\":%d,"
        "\"appThemed\":%d,\"buttonThemed\":%d,\"ncEnabled\":%d,\"ncHr\":%ld,\"dwmAvailable\":%d,"
        "\"pid\":%lu,\"hwnd\":\"0x%08lx%08lx\",\"utc\":\"%04u-%02u-%02uT%02u:%02u:%02u.%03uZ\",\"dpi\":%d,"
        "\"active\":%d,\"maximized\":%d,\"windowRect\":[%ld,%ld,%ld,%ld],\"clientSize\":[%ld,%ld]}\n",
        event, unsigned(sizeof(void*) * 8), clientThemeOnly, GetThemeAppProperties(), IsThemeActive(),
        IsAppThemed(), GetWindowTheme(button) != nullptr, enabled, nc, getDwmAttribute != nullptr,
        GetCurrentProcessId(), static_cast<DWORD>(handle >> 32), static_cast<DWORD>(handle),
        now.wYear, now.wMonth, now.wDay, now.wHour, now.wMinute,
        now.wSecond, now.wMilliseconds, dpi, GetForegroundWindow() == window, IsZoomed(window),
        outer.left, outer.top, outer.right, outer.bottom, client.right, client.bottom);
    HANDLE file = CreateFileW(path, startup ? GENERIC_WRITE : FILE_APPEND_DATA,
        FILE_SHARE_READ | FILE_SHARE_WRITE, nullptr, startup ? CREATE_ALWAYS : OPEN_ALWAYS, 0, nullptr);
    if (file != INVALID_HANDLE_VALUE) {
        DWORD written;
        WriteFile(file, data, length, &written, nullptr);
        CloseHandle(file);
    }
}
static LRESULT CALLBACK WindowProc(HWND window,UINT message,WPARAM wParam,LPARAM lParam) {
    if(message==WM_TIMER && wParam==1){Report(window,"startup",true);KillTimer(window,1);return 0;}
    if(message==WM_DESTROY){PostQuitMessage(0);return 0;}
    return DefWindowProcW(window,message,wParam,lParam);
}

static HMODULE LoadDwm() {
    wchar_t path[MAX_PATH];
    constexpr wchar_t suffix[] = L"\\dwmapi.dll";
    UINT length = GetSystemDirectoryW(path, ARRAYSIZE(path));
    if (!length || length >= ARRAYSIZE(path) - ARRAYSIZE(suffix)) return nullptr;
    lstrcpyW(path + length, suffix);
    return LoadLibraryW(path);
}

static int RunProbe(HINSTANCE instance, PCWSTR commandLine) {
    bool xpReference = lstrcmpW(commandLine, L"--xp-reference") == 0;
    HMODULE dwm = nullptr;
    if (xpReference) {
        OSVERSIONINFOEXW version{};
        version.dwOSVersionInfoSize = sizeof(version);
        if (sizeof(void*) != 4 || !GetVersionExW(reinterpret_cast<OSVERSIONINFOW*>(&version)) ||
            version.dwMajorVersion != 5 || version.dwMinorVersion != 1 || version.wServicePackMajor != 3) return 2;
    } else {
        wchar_t computer[64];
        DWORD size = ARRAYSIZE(computer);
        if (!GetComputerNameW(computer, &size) || lstrcmpiW(computer, L"AEROFORGE-LAB")) return 2;
        auto setProcessDpiAware = reinterpret_cast<BOOL (WINAPI*)()>(
            GetProcAddress(GetModuleHandleW(L"user32.dll"), "SetProcessDPIAware"));
        if (setProcessDpiAware) setProcessDpiAware();
        dwm = LoadDwm();
        if (dwm) getDwmAttribute = reinterpret_cast<decltype(getDwmAttribute)>(GetProcAddress(dwm, "DwmGetWindowAttribute"));
    }
    HDC screen=GetDC(nullptr);dpi=GetDeviceCaps(screen,LOGPIXELSX);ReleaseDC(nullptr,screen);
    auto Scale=[&](int value){return MulDiv(value,dpi,96);};
    wchar_t manifest[MAX_PATH];
    if (!ExecutablePathWithSuffix(manifest, L".manifest")) return 3;
    ACTCTXW context{};
    context.cbSize = sizeof(context);
    context.lpSource = manifest;
    HANDLE activation = CreateActCtxW(&context);
    ULONG_PTR cookie = 0;
    if(activation==INVALID_HANDLE_VALUE||!ActivateActCtx(activation,&cookie))return 3;
    // Compare the same native window with and without non-client theming.
    clientThemeOnly=lstrcmpW(commandLine,L"--client-theme-only")==0;
    if(clientThemeOnly)SetThemeAppProperties(GetThemeAppProperties()&~STAP_ALLOW_NONCLIENT);
    INITCOMMONCONTROLSEX controls{sizeof(controls),ICC_WIN95_CLASSES|ICC_PROGRESS_CLASS};InitCommonControlsEx(&controls);
    WNDCLASSW type{};type.lpfnWndProc=WindowProc;type.hInstance=instance;type.lpszClassName=L"WinMimXpControls";type.hCursor=LoadCursorW(nullptr,IDC_ARROW);type.hbrBackground=(HBRUSH)(COLOR_BTNFACE+1);RegisterClassW(&type);
    RECT workArea{0, 0, GetSystemMetrics(SM_CXSCREEN), GetSystemMetrics(SM_CYSCREEN)};
    SystemParametersInfoW(SPI_GETWORKAREA, 0, &workArea, 0);
    int width = Scale(520), height = Scale(440);
    int left = Scale(sizeof(void*) == 8 ? 50 : 600), top = Scale(100);
    if (left + width > workArea.right - workArea.left) left = Scale(50);
    if (left + width > workArea.right - workArea.left) left = 0;
    if (top + height > workArea.bottom - workArea.top) top = 0;
    HWND window = CreateWindowW(type.lpszClassName, L"Проверка Luna", WS_OVERLAPPEDWINDOW,
        workArea.left + left, workArea.top + top, width, height, nullptr, nullptr, instance, nullptr);
    HFONT font=CreateFontW(-Scale(11),0,0,0,FW_NORMAL,FALSE,FALSE,FALSE,DEFAULT_CHARSET,OUT_DEFAULT_PRECIS,CLIP_DEFAULT_PRECIS,NONANTIALIASED_QUALITY,DEFAULT_PITCH,L"Tahoma");
    auto Child=[&](const wchar_t* cls,const wchar_t* text,DWORD style,int x,int y,int width,int height){
        HWND child=CreateWindowW(cls,text,WS_CHILD|WS_VISIBLE|style,Scale(x),Scale(y),Scale(width),Scale(height),window,nullptr,instance,nullptr);
        SendMessageW(child,WM_SETFONT,(WPARAM)font,TRUE);return child;
    };
    button=Child(L"BUTTON",L"Кнопка",BS_PUSHBUTTON,20,20,110,28);
    EnableWindow(Child(L"BUTTON",L"Недоступно",BS_PUSHBUTTON,150,20,110,28),FALSE);
    Child(L"BUTTON",L"Флажок",BS_AUTOCHECKBOX,20,65,130,24);
    Child(L"BUTTON",L"Вариант",BS_AUTORADIOBUTTON,170,65,130,24);
    Child(L"EDIT",L"Поле ввода",WS_BORDER|ES_AUTOHSCROLL,20,105,260,25);
    HWND tab=Child(WC_TABCONTROLW,L"",0,20,150,460,100);TCITEMW item{};item.mask=TCIF_TEXT;item.pszText=(PWSTR)L"Общие";TabCtrl_InsertItem(tab,0,&item);item.pszText=(PWSTR)L"Настройка";TabCtrl_InsertItem(tab,1,&item);
    HWND progress=Child(PROGRESS_CLASSW,L"",0,20,275,270,24);SendMessageW(progress,PBM_SETPOS,65,0);
    HWND list=Child(L"LISTBOX",L"",WS_BORDER|WS_VSCROLL,310,265,170,85);SendMessageW(list,LB_ADDSTRING,0,(LPARAM)L"Первый элемент");SendMessageW(list,LB_ADDSTRING,0,(LPARAM)L"Второй элемент");
    Child(L"SCROLLBAR",L"",SBS_HORZ,20,325,270,18);
    if(clientThemeOnly)SendMessageW(window,WM_THEMECHANGED,0,0);
    // A backend launcher can supply SW_HIDE for the first ShowWindow call.
    SetTimer(window,1,6000,nullptr);ShowWindow(window,SW_SHOWNORMAL);ShowWindow(window,SW_SHOWNORMAL);UpdateWindow(window);
    // F8 records state for the next desktop screenshot. F9 changes only the
    // application's non-client opt-in and records the existing HWND on both sides.
    MSG message;
    while (GetMessageW(&message, nullptr, 0, 0) > 0) {
        if (message.message == WM_KEYDOWN && (message.wParam == VK_F8 || message.wParam == VK_F9) &&
            (message.hwnd == window || IsChild(window, message.hwnd))) {
            if (!(message.lParam & (1L << 30))) {
                if (message.wParam == VK_F9) {
                    Report(window, "before-toggle");
                    SetThemeAppProperties(GetThemeAppProperties() ^ STAP_ALLOW_NONCLIENT);
                    SendMessageW(window, WM_THEMECHANGED, 0, 0);
                    Report(window, "after-toggle");
                } else {
                    Report(window, "capture");
                }
            }
            continue;
        }
        TranslateMessage(&message);
        DispatchMessageW(&message);
    }
    DeleteObject(font);
    DeactivateActCtx(0, cookie);
    ReleaseActCtx(activation);
    if (dwm) FreeLibrary(dwm);
    return 0;
}

int WINAPI wWinMain(HINSTANCE instance, HINSTANCE, PWSTR commandLine, int) {
    return RunProbe(instance, commandLine);
}

// The XP fixture can be linked without the toolchain's modern CRT startup.
extern "C" [[noreturn]] void WINAPI WinMimProbeEntry() {
    PCWSTR args = GetCommandLineW();
    if (*args == L'"') {
        ++args;
        while (*args && *args != L'"') ++args;
        if (*args) ++args;
    } else {
        while (*args > L' ') ++args;
    }
    while (*args && *args <= L' ') ++args;
    ExitProcess(RunProbe(GetModuleHandleW(nullptr), args));
}
