// Original WinMim code, GPL-3.0.
// Adds classic Windows XP physical memory readout to winver.exe (About Windows)
// without requiring external debug symbols.
#include <windows.h>
#include <string>

using DialogBoxParamWFn = INT_PTR(WINAPI*)(HINSTANCE, LPCWSTR, HWND, DLGPROC, LPARAM);
static DialogBoxParamWFn origDialogBoxParamW = nullptr;
static DLGPROC origAboutDlgProc = nullptr;
static HFONT g_memFont = nullptr;

static std::wstring FormatKilobytes(ULONGLONG kb) {
    std::wstring digits = std::to_wstring(kb);
    std::wstring grouped;
    int len = static_cast<int>(digits.size());
    for (int i = 0; i < len; ++i) {
        if (i > 0 && (len - i) % 3 == 0) grouped += L' ';
        grouped += digits[i];
    }
    return grouped;
}

static bool IsRussianUi() {
    LANGID lang = GetUserDefaultUILanguage();
    return PRIMARYLANGID(lang) == LANG_RUSSIAN;
}

static void InjectPhysicalMemoryLabel(HWND dlg) {
    if (!dlg || GetDlgItem(dlg, 13579) != nullptr) return;
    MEMORYSTATUSEX ms{sizeof(ms)};
    if (!GlobalMemoryStatusEx(&ms)) return;
    ULONGLONG kb = (ms.ullTotalPhys + 512) / 1024;
    std::wstring label = IsRussianUi()
        ? (L"Доступно физической памяти Windows:  " + FormatKilobytes(kb) + L" КБ")
        : (L"Physical memory available to Windows:  " + FormatKilobytes(kb) + L" KB");

    RECT rc{};
    GetClientRect(dlg, &rc);
    HWND okBtn = GetDlgItem(dlg, IDOK);
    int y = rc.bottom - 52;
    if (okBtn) {
        RECT okRc{};
        GetWindowRect(okBtn, &okRc);
        MapWindowPoints(HWND_DESKTOP, dlg, reinterpret_cast<LPPOINT>(&okRc), 2);
        y = okRc.top - 22;
    }
    HWND st = CreateWindowExW(
        0, L"STATIC", label.c_str(),
        WS_CHILD | WS_VISIBLE | SS_LEFT,
        68, y, rc.right - 84, 18,
        dlg, reinterpret_cast<HMENU>(static_cast<INT_PTR>(13579)),
        GetModuleHandleW(nullptr), nullptr);
    if (st) {
        if (!g_memFont) {
            NONCLIENTMETRICSW ncm{sizeof(ncm)};
            if (SystemParametersInfoW(SPI_GETNONCLIENTMETRICS, sizeof(ncm), &ncm, 0))
                g_memFont = CreateFontIndirectW(&ncm.lfMessageFont);
        }
        if (g_memFont) SendMessageW(st, WM_SETFONT, reinterpret_cast<WPARAM>(g_memFont), TRUE);
    }
}

static INT_PTR CALLBACK AboutDlgProcHook(HWND dlg, UINT msg, WPARAM wp, LPARAM lp) {
    INT_PTR res = origAboutDlgProc ? origAboutDlgProc(dlg, msg, wp, lp) : 0;
    if (msg == WM_INITDIALOG) {
        InjectPhysicalMemoryLabel(dlg);
    }
    return res;
}

static INT_PTR WINAPI DialogBoxParamWHook(HINSTANCE inst, LPCWSTR tmpl, HWND parent, DLGPROC proc, LPARAM param) {
    if (proc && IS_INTRESOURCE(tmpl) && reinterpret_cast<ULONG_PTR>(tmpl) == 14352) {
        origAboutDlgProc = proc;
        return origDialogBoxParamW(inst, tmpl, parent, AboutDlgProcHook, param);
    }
    return origDialogBoxParamW(inst, tmpl, parent, proc, param);
}

BOOL Wh_ModInit() {
    auto user32 = GetModuleHandleW(L"user32.dll");
    if (!user32) user32 = LoadLibraryW(L"user32.dll");
    if (!user32) return FALSE;
    return Wh_SetFunctionHook(
        reinterpret_cast<void*>(GetProcAddress(user32, "DialogBoxParamW")),
        reinterpret_cast<void*>(DialogBoxParamWHook),
        reinterpret_cast<void**>(&origDialogBoxParamW));
}

void Wh_ModUninit() {
    if (g_memFont) {
        DeleteObject(g_memFont);
        g_memFont = nullptr;
    }
}
