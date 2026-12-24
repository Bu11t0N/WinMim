// ==WindhawkMod==
// @id              winmim-seven-taskbar
// @name            WinMim: Windows 7 Aero taskbar buttons
// @description     Renders Windows 7 Aero glossy taskbar buttons using TaskBand2Composited, fixes thumbnail close-bar overlap and dark-mode flyout chrome, applies Aero glass frame and fallback Customize link to tray overflow.
// @version         0.7.0
// @author          WinMim contributors
// @license         GPL-3.0
// @include         explorer.exe
// @architecture    x86-64
// @compilerOptions -luxtheme -ldwmapi -lcomctl32 -lgdi32 -luser32 -lshell32
// ==/WindhawkMod==

#include <windows.h>
#include <commctrl.h>
#include <dwmapi.h>
#include <shellapi.h>
#include <uxtheme.h>
#include <windhawk_utils.h>
#include <atomic>
#include <cwctype>
#include <mutex>
#include <string>
#include <unordered_map>
#include <unordered_set>
#include <vector>

typedef struct tagBUTTONRENDERINFOSTATES
{
    char data[12];
} BUTTONRENDERINFOSTATES, *PBUTTONRENDERINFOSTATES;

using CTaskBtnGroup__DrawBar_t = void(__cdecl*)(void* pThis, HDC hDC, void* pRenderInfo, PBUTTONRENDERINFOSTATES pRenderStates);
using CTaskBtnGroup_GetGroupType_t = int(__cdecl*)(void* pThis);
using CTaskBtnGroup_GetNumItems_t = int(__cdecl*)(void* pThis);
using CreateWindowExW_t = HWND(WINAPI*)(DWORD, LPCWSTR, LPCWSTR, DWORD, int, int, int, int, HWND, HMENU, HINSTANCE, LPVOID);
using OpenThemeData_t = HTHEME(WINAPI*)(HWND, LPCWSTR);
using OpenThemeDataEx_t = HTHEME(WINAPI*)(HWND, LPCWSTR, DWORD);
using OpenThemeDataForDpi_t = HTHEME(WINAPI*)(HWND, LPCWSTR, UINT);
using CloseThemeData_t = HRESULT(WINAPI*)(HTHEME);
using DrawThemeBackground_t = HRESULT(WINAPI*)(HTHEME, HDC, int, int, LPCRECT, LPCRECT);
using DrawThemeBackgroundEx_t = HRESULT(WINAPI*)(HTHEME, HDC, int, int, LPCRECT, const DTBGOPTS*);
using DrawThemeTextEx_t = HRESULT(WINAPI*)(HTHEME, HDC, int, int, LPCWSTR, int, DWORD, LPRECT, const DTTOPTS*);

struct ACCENT_POLICY
{
    int AccentState;
    int AccentFlags;
    DWORD GradientColor;
    int AnimationId;
};

struct WINDOWCOMPOSITIONATTRIBDATA
{
    int Attrib;
    PVOID pvData;
    SIZE_T cbData;
};

using SetWindowCompositionAttribute_t = BOOL(WINAPI*)(HWND, WINDOWCOMPOSITIONATTRIBDATA*);
using AllowDarkModeForWindow_t = BOOL(WINAPI*)(HWND, BOOL);

static constexpr int WCA_ACCENT_POLICY = 19;
static constexpr int ACCENT_ENABLE_BLURBEHIND = 3;
static constexpr int ACCENT_ENABLE_ACRYLICBLURBEHIND = 4;
static constexpr DWORD DWMWA_USE_IMMERSIVE_DARK_MODE_VAL = 20;

static SetWindowCompositionAttribute_t SetWindowCompositionAttribute_orig = nullptr;
static AllowDarkModeForWindow_t AllowDarkModeForWindow_fn = nullptr;

static CTaskBtnGroup__DrawBar_t CTaskBtnGroup__DrawBar_orig = nullptr;
static CTaskBtnGroup_GetGroupType_t CTaskBtnGroup_GetGroupType_orig = nullptr;
static CTaskBtnGroup_GetNumItems_t CTaskBtnGroup_GetNumItems_orig = nullptr;
static CreateWindowExW_t CreateWindowExW_orig = nullptr;
static OpenThemeData_t OpenThemeData_orig = nullptr;
static OpenThemeDataEx_t OpenThemeDataEx_orig = nullptr;
static OpenThemeDataForDpi_t OpenThemeDataForDpi_orig = nullptr;
static CloseThemeData_t CloseThemeData_orig = nullptr;
static DrawThemeBackground_t DrawThemeBackground_orig = nullptr;
static DrawThemeBackgroundEx_t DrawThemeBackgroundEx_orig = nullptr;
static DrawThemeTextEx_t DrawThemeTextEx_orig = nullptr;

static std::atomic_bool g_unloading{false};
static std::wstring g_uiLanguage;
static bool g_overflowLinkHovered = false;
static bool g_overflowLinkPressed = false;

static std::mutex g_stateMutex;
static std::unordered_set<HWND> g_subclassedTaskLists;
static std::unordered_map<HWND, HTHEME> g_taskListThemes;
static std::unordered_set<HTHEME> g_extendedUiThemes;
static std::unordered_set<HWND> g_subclassedPopups;

static thread_local HWND tl_currentTaskList = nullptr;
static thread_local HWND tl_stackList[8]{};
static thread_local int tl_depth = 0;

static bool IsWindowOfCurrentProcess(HWND hWnd)
{
    DWORD pid = 0;
    GetWindowThreadProcessId(hWnd, &pid);
    return pid == GetCurrentProcessId();
}

static bool ContainsInsensitive(LPCWSTR haystack, LPCWSTR needle)
{
    if (!haystack || !needle || !*needle)
        return false;
    const size_t needleLen = wcslen(needle);
    for (LPCWSTR p = haystack; *p; ++p)
    {
        if (_wcsnicmp(p, needle, needleLen) == 0)
            return true;
    }
    return false;
}

static void TrackExtendedUiTheme(HTHEME hTheme, LPCWSTR pszClassList)
{
    if (!hTheme || !pszClassList)
        return;
    if (ContainsInsensitive(pszClassList, L"TaskbandExtendedUI"))
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        g_extendedUiThemes.insert(hTheme);
    }
}

static bool IsExtendedUiTheme(HTHEME hTheme)
{
    if (!hTheme)
        return false;
    std::lock_guard<std::mutex> lock(g_stateMutex);
    return g_extendedUiThemes.find(hTheme) != g_extendedUiThemes.end();
}

static bool IsFlyoutLightTargetClass(HWND hWnd)
{
    if (!hWnd || !IsWindow(hWnd))
        return false;
    wchar_t cls[64]{};
    if (!GetClassNameW(hWnd, cls, ARRAYSIZE(cls)))
        return false;
    return _wcsicmp(cls, L"TaskListThumbnailWnd") == 0
        || _wcsicmp(cls, L"TaskListOverlayWnd") == 0
        || _wcsicmp(cls, L"LauncherTipWnd") == 0
        || ContainsInsensitive(cls, L"JumpList");
}

static bool IsCompositionLightTargetClass(HWND hWnd)
{
    if (!hWnd || !IsWindow(hWnd))
        return false;
    wchar_t cls[64]{};
    if (!GetClassNameW(hWnd, cls, ARRAYSIZE(cls)))
        return false;
    return _wcsicmp(cls, L"TaskListThumbnailWnd") == 0
        || _wcsicmp(cls, L"TaskListOverlayWnd") == 0;
}

static LPCWSTR StripDarkModePrefixForFlyout(HWND hWnd, LPCWSTR pszClassList, std::wstring& buffer)
{
    if (!pszClassList || !IsFlyoutLightTargetClass(hWnd))
        return pszClassList;
    static const wchar_t* const kPrefixes[] = {
        L"DarkMode_TaskbandExtendedUI",
        L"DarkMode_ImmersiveStart",
        L"DarkMode_ItemsView"
    };
    for (const wchar_t* prefix : kPrefixes)
    {
        if (ContainsInsensitive(pszClassList, prefix))
        {
            buffer.assign(pszClassList);
            const std::wstring darkTok = L"DarkMode_";
            size_t pos = 0;
            while ((pos = buffer.find(darkTok, pos)) != std::wstring::npos)
                buffer.erase(pos, darkTok.size());
            return buffer.c_str();
        }
    }
    return pszClassList;
}

static void ApplyLightFlyoutAttributes(HWND hWnd)
{
    if (!hWnd || !IsWindow(hWnd) || !IsWindowOfCurrentProcess(hWnd))
        return;
    if (!IsFlyoutLightTargetClass(hWnd))
        return;
    BOOL useDark = FALSE;
    DwmSetWindowAttribute(hWnd, DWMWA_USE_IMMERSIVE_DARK_MODE_VAL, &useDark, sizeof(useDark));
    if (AllowDarkModeForWindow_fn)
        AllowDarkModeForWindow_fn(hWnd, FALSE);
}

static BOOL WINAPI SetWindowCompositionAttribute_hook(HWND hWnd, WINDOWCOMPOSITIONATTRIBDATA* pAttrData)
{
    if (!g_unloading && pAttrData && pAttrData->Attrib == WCA_ACCENT_POLICY &&
        pAttrData->pvData && pAttrData->cbData >= sizeof(ACCENT_POLICY) &&
        IsCompositionLightTargetClass(hWnd))
    {
        auto* policy = reinterpret_cast<ACCENT_POLICY*>(pAttrData->pvData);
        if (policy->AccentState == ACCENT_ENABLE_ACRYLICBLURBEHIND)
        {
            const BYTE r = static_cast<BYTE>(policy->GradientColor & 0xFF);
            const BYTE g = static_cast<BYTE>((policy->GradientColor >> 8) & 0xFF);
            const BYTE b = static_cast<BYTE>((policy->GradientColor >> 16) & 0xFF);
            const int lum = (299 * r + 587 * g + 114 * b) / 1000;
            if (lum < 140)
            {
                ACCENT_POLICY replacement{ ACCENT_ENABLE_BLURBEHIND, 0, 0, 0 };
                WINDOWCOMPOSITIONATTRIBDATA patched{ WCA_ACCENT_POLICY, &replacement, sizeof(replacement) };
                ApplyLightFlyoutAttributes(hWnd);
                return SetWindowCompositionAttribute_orig(hWnd, &patched);
            }
        }
    }
    return SetWindowCompositionAttribute_orig(hWnd, pAttrData);
}

static HTHEME WINAPI OpenThemeData_hook(HWND hwnd, LPCWSTR pszClassList)
{
    std::wstring stripped;
    LPCWSTR effective = !g_unloading ? StripDarkModePrefixForFlyout(hwnd, pszClassList, stripped) : pszClassList;
    HTHEME hTheme = OpenThemeData_orig(hwnd, effective);
    if (!g_unloading && hTheme)
        TrackExtendedUiTheme(hTheme, effective);
    return hTheme;
}

static HTHEME WINAPI OpenThemeDataEx_hook(HWND hwnd, LPCWSTR pszClassList, DWORD dwFlags)
{
    std::wstring stripped;
    LPCWSTR effective = !g_unloading ? StripDarkModePrefixForFlyout(hwnd, pszClassList, stripped) : pszClassList;
    HTHEME hTheme = OpenThemeDataEx_orig(hwnd, effective, dwFlags);
    if (!g_unloading && hTheme)
        TrackExtendedUiTheme(hTheme, effective);
    return hTheme;
}

static HTHEME WINAPI OpenThemeDataForDpi_hook(HWND hwnd, LPCWSTR pszClassList, UINT dpi)
{
    std::wstring stripped;
    LPCWSTR effective = !g_unloading ? StripDarkModePrefixForFlyout(hwnd, pszClassList, stripped) : pszClassList;
    HTHEME hTheme = OpenThemeDataForDpi_orig(hwnd, effective, dpi);
    if (!g_unloading && hTheme)
        TrackExtendedUiTheme(hTheme, effective);
    return hTheme;
}

static HRESULT WINAPI CloseThemeData_hook(HTHEME hTheme)
{
    if (hTheme)
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        g_extendedUiThemes.erase(hTheme);
    }
    return CloseThemeData_orig(hTheme);
}

static HRESULT WINAPI DrawThemeBackground_hook(
    HTHEME hTheme, HDC hdc, int iPartId, int iStateId, LPCRECT pRect, LPCRECT pClipRect)
{
    // In W7Aero-Redstone\style.msstyles, TaskbandExtendedUI Win10 shadow parts (11=Left, 12=Top)
    // map to incompatible sprites (left sliver and CloseCaption glyph); skip them cleanly.
    if (!g_unloading && (iPartId == 11 || iPartId == 12) && IsExtendedUiTheme(hTheme))
        return S_OK;
    return DrawThemeBackground_orig(hTheme, hdc, iPartId, iStateId, pRect, pClipRect);
}

static HRESULT WINAPI DrawThemeBackgroundEx_hook(
    HTHEME hTheme, HDC hdc, int iPartId, int iStateId, LPCRECT pRect, const DTBGOPTS* pOptions)
{
    if (!g_unloading && (iPartId == 11 || iPartId == 12) && IsExtendedUiTheme(hTheme))
        return S_OK;
    return DrawThemeBackgroundEx_orig(hTheme, hdc, iPartId, iStateId, pRect, pOptions);
}

static HRESULT WINAPI DrawThemeTextEx_hook(
    HTHEME hTheme, HDC hdc, int iPartId, int iStateId, LPCWSTR pszText, int cchText,
    DWORD dwTextFlags, LPRECT pRect, const DTTOPTS* pOptions)
{
    // aero-tray passes DTT_COMPOSITED for FLYOUT_LINK (part 4; FLYOUT_LABEL is 3) even onto non-DIB window DCs,
    // which causes uxtheme to leave the "Customize..." / "Настроить..." link invisible.
    if (!g_unloading && pOptions && (pOptions->dwFlags & DTT_COMPOSITED) &&
        (iPartId == 3 || iPartId == 4) && hdc && GetObjectType(hdc) == OBJ_DC)
    {
        DTTOPTS fixed = *pOptions;
        fixed.dwFlags &= ~DTT_COMPOSITED;
        return DrawThemeTextEx_orig(hTheme, hdc, iPartId, iStateId, pszText, cchText, dwTextFlags, pRect, &fixed);
    }
    return DrawThemeTextEx_orig(hTheme, hdc, iPartId, iStateId, pszText, cchText, dwTextFlags, pRect, pOptions);
}

static bool UseRussianLabels()
{
    if (g_uiLanguage == L"ru")
        return true;
    if (g_uiLanguage == L"en")
        return false;
    return PRIMARYLANGID(GetUserDefaultUILanguage()) == LANG_RUSSIAN;
}

static UINT GetWindowDpiSafe(HWND hWnd)
{
    using GetDpiForWindowFn = UINT(WINAPI*)(HWND);
    static auto fn = reinterpret_cast<GetDpiForWindowFn>(
        GetProcAddress(GetModuleHandleW(L"user32.dll"), "GetDpiForWindow"));
    if (fn && hWnd)
    {
        UINT dpi = fn(hWnd);
        if (dpi >= 72)
            return dpi;
    }
    return 96;
}

static bool HasSysLinkChild(HWND hWnd)
{
    return hWnd && FindWindowExW(hWnd, nullptr, L"SysLink", nullptr) != nullptr;
}

static bool ComputeCustomizeLinkRect(HWND hWnd, RECT& outFooter, RECT& outLink, UINT& outDpi)
{
    RECT rc{};
    if (!GetClientRect(hWnd, &rc))
        return false;
    outDpi = GetWindowDpiSafe(hWnd);
    const int footerH = MulDiv(43, static_cast<int>(outDpi), 96);
    if ((rc.bottom - rc.top) <= footerH + 16 || (rc.right - rc.left) <= 24)
        return false;

    outFooter = { 0, rc.bottom - footerH, rc.right, rc.bottom };
    const wchar_t* label = UseRussianLabels() ? L"\u041D\u0430\u0441\u0442\u0440\u043E\u0438\u0442\u044C..." : L"Customize...";
    SIZE sz{ 72, 16 };
    if (HDC hdc = GetDC(hWnd))
    {
        HFONT font = CreateFontW(-MulDiv(9, static_cast<int>(outDpi), 72), 0, 0, 0, FW_NORMAL, FALSE, FALSE, FALSE,
            DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY, DEFAULT_PITCH | FF_SWISS, L"Segoe UI");
        HGDIOBJ oldFont = font ? SelectObject(hdc, font) : nullptr;
        GetTextExtentPoint32W(hdc, label, static_cast<int>(wcslen(label)), &sz);
        if (oldFont)
            SelectObject(hdc, oldFont);
        if (font)
            DeleteObject(font);
        ReleaseDC(hWnd, hdc);
    }

    const int padX = MulDiv(4, static_cast<int>(outDpi), 96);
    const int padY = MulDiv(4, static_cast<int>(outDpi), 96);
    const int cx = (outFooter.left + outFooter.right) / 2;
    const int cy = (outFooter.top + outFooter.bottom) / 2;
    const int halfW = sz.cx / 2 + padX;
    const int halfH = sz.cy / 2 + padY;
    outLink = { cx - halfW, cy - halfH, cx + halfW, cy + halfH };
    return true;
}

static void PaintOverflowCustomizeLink(HWND hWnd, HDC hdc)
{
    if (!hdc || HasSysLinkChild(hWnd))
        return;
    RECT rcFooter{}, rcLink{};
    UINT dpi = 96;
    if (!ComputeCustomizeLinkRect(hWnd, rcFooter, rcLink, dpi))
        return;

    const wchar_t* label = UseRussianLabels() ? L"\u041D\u0430\u0441\u0442\u0440\u043E\u0438\u0442\u044C..." : L"Customize...";
    const int saved = SaveDC(hdc);
    HFONT font = CreateFontW(-MulDiv(9, static_cast<int>(dpi), 72), 0, 0, 0, FW_NORMAL, FALSE,
        g_overflowLinkHovered ? TRUE : FALSE, FALSE,
        DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY, DEFAULT_PITCH | FF_SWISS, L"Segoe UI");
    if (font)
        SelectObject(hdc, font);
    SetBkMode(hdc, TRANSPARENT);
    SetTextColor(hdc, g_overflowLinkHovered ? RGB(0, 84, 180) : RGB(0, 102, 204));
    DrawTextW(hdc, label, -1, &rcFooter, DT_SINGLELINE | DT_CENTER | DT_VCENTER | DT_NOPREFIX);
    if (font)
        DeleteObject(font);
    RestoreDC(hdc, saved);
}

static LRESULT CALLBACK AeroPopupSubclassProc(
    HWND hWnd, UINT uMsg, WPARAM wParam, LPARAM lParam, DWORD_PTR)
{
    if (uMsg == WM_WINDOWPOSCHANGING)
    {
        auto* wp = reinterpret_cast<WINDOWPOS*>(lParam);
        if (!g_unloading && wp && (!(wp->flags & SWP_NOMOVE) || !(wp->flags & SWP_NOSIZE)))
        {
            RECT rcCurrent{};
            GetWindowRect(hWnd, &rcCurrent);
            const int curW = rcCurrent.right - rcCurrent.left;
            const int curH = rcCurrent.bottom - rcCurrent.top;
            const int x = (wp->flags & SWP_NOMOVE) ? rcCurrent.left : wp->x;
            const int y = (wp->flags & SWP_NOMOVE) ? rcCurrent.top : wp->y;
            const int w = (wp->flags & SWP_NOSIZE) ? curW : wp->cx;
            const int h = (wp->flags & SWP_NOSIZE) ? curH : wp->cy;
            if (w > 0 && h > 0)
            {
                HMONITOR hm = MonitorFromWindow(hWnd, MONITOR_DEFAULTTONEAREST);
                MONITORINFO mi{ sizeof(mi) };
                if (GetMonitorInfoW(hm, &mi))
                {
                    const int gap = MulDiv(8, static_cast<int>(GetWindowDpiSafe(hWnd)), 96);
                    RECT rcSafe = mi.rcWork;
                    HWND hTray = FindWindowW(L"Shell_TrayWnd", nullptr);
                    RECT rcTray{};
                    if (hTray && IsWindowVisible(hTray) && GetWindowRect(hTray, &rcTray) &&
                        MonitorFromWindow(hTray, MONITOR_DEFAULTTONEAREST) == hm)
                    {
                        const int trayW = rcTray.right - rcTray.left;
                        const int trayH = rcTray.bottom - rcTray.top;
                        if (trayW > trayH)
                        {
                            if (rcTray.top > mi.rcMonitor.top + (mi.rcMonitor.bottom - mi.rcMonitor.top) / 2 && rcTray.top < rcSafe.bottom)
                                rcSafe.bottom = rcTray.top;
                            else if (rcTray.bottom < mi.rcMonitor.top + (mi.rcMonitor.bottom - mi.rcMonitor.top) / 2 && rcTray.bottom > rcSafe.top)
                                rcSafe.top = rcTray.bottom;
                        }
                        else
                        {
                            if (rcTray.left > mi.rcMonitor.left + (mi.rcMonitor.right - mi.rcMonitor.left) / 2 && rcTray.left < rcSafe.right)
                                rcSafe.right = rcTray.left;
                            else if (rcTray.right < mi.rcMonitor.left + (mi.rcMonitor.right - mi.rcMonitor.left) / 2 && rcTray.right > rcSafe.left)
                                rcSafe.left = rcTray.right;
                        }
                    }
                    int nx = x;
                    int ny = y;
                    if (rcSafe.bottom < mi.rcMonitor.bottom && ny + h > rcSafe.bottom - gap)
                    {
                        ny = rcSafe.bottom - gap - h;
                        if (ny < rcSafe.top)
                            ny = rcSafe.top;
                    }
                    else if (rcSafe.top > mi.rcMonitor.top && ny < rcSafe.top + gap)
                    {
                        ny = rcSafe.top + gap;
                        if (ny + h > rcSafe.bottom)
                            ny = rcSafe.bottom - h;
                    }
                    if (rcSafe.right < mi.rcMonitor.right && nx + w > rcSafe.right - gap)
                    {
                        nx = rcSafe.right - gap - w;
                        if (nx < rcSafe.left)
                            nx = rcSafe.left;
                    }
                    else if (rcSafe.left > mi.rcMonitor.left && nx < rcSafe.left + gap)
                    {
                        nx = rcSafe.left + gap;
                        if (nx + w > rcSafe.right)
                            nx = rcSafe.right - w;
                    }
                    if (nx != x || ny != y)
                    {
                        wp->x = nx;
                        wp->y = ny;
                        wp->flags &= ~SWP_NOMOVE;
                    }
                }
            }
        }
    }
    else if (uMsg == WM_NCHITTEST)
    {
        LRESULT lr = DefSubclassProc(hWnd, uMsg, wParam, lParam);
        switch (lr)
        {
            case HTTOP:
            case HTTOPRIGHT:
            case HTRIGHT:
            case HTBOTTOMRIGHT:
            case HTBOTTOM:
            case HTBOTTOMLEFT:
            case HTLEFT:
            case HTTOPLEFT:
                return HTBORDER;
            default:
                return lr;
        }
    }
    else if (uMsg == WM_PAINT)
    {
        LRESULT lr = DefSubclassProc(hWnd, uMsg, wParam, lParam);
        if (!g_unloading && !HasSysLinkChild(hWnd))
        {
            if (HDC hdc = GetDC(hWnd))
            {
                PaintOverflowCustomizeLink(hWnd, hdc);
                ReleaseDC(hWnd, hdc);
            }
        }
        return lr;
    }
    else if (uMsg == WM_PRINTCLIENT)
    {
        LRESULT lr = DefSubclassProc(hWnd, uMsg, wParam, lParam);
        if (!g_unloading && !HasSysLinkChild(hWnd))
            PaintOverflowCustomizeLink(hWnd, reinterpret_cast<HDC>(wParam));
        return lr;
    }
    else if (uMsg == WM_MOUSEMOVE)
    {
        if (!g_unloading && !HasSysLinkChild(hWnd))
        {
            RECT rcFooter{}, rcLink{};
            UINT dpi = 96;
            bool hit = false;
            if (ComputeCustomizeLinkRect(hWnd, rcFooter, rcLink, dpi))
            {
                POINT pt{ static_cast<short>(LOWORD(lParam)), static_cast<short>(HIWORD(lParam)) };
                hit = PtInRect(&rcLink, pt) != FALSE;
            }
            if (hit != g_overflowLinkHovered)
            {
                g_overflowLinkHovered = hit;
                if (hit)
                {
                    TRACKMOUSEEVENT tme{ sizeof(tme), TME_LEAVE, hWnd, 0 };
                    TrackMouseEvent(&tme);
                }
                InvalidateRect(hWnd, &rcFooter, FALSE);
            }
        }
    }
    else if (uMsg == WM_MOUSELEAVE)
    {
        if (g_overflowLinkHovered || g_overflowLinkPressed)
        {
            g_overflowLinkHovered = false;
            g_overflowLinkPressed = false;
            RECT rcFooter{}, rcLink{};
            UINT dpi = 96;
            if (ComputeCustomizeLinkRect(hWnd, rcFooter, rcLink, dpi))
                InvalidateRect(hWnd, &rcFooter, FALSE);
        }
    }
    else if (uMsg == WM_SETCURSOR)
    {
        if (!g_unloading && LOWORD(lParam) == HTCLIENT && !HasSysLinkChild(hWnd))
        {
            RECT rcFooter{}, rcLink{};
            UINT dpi = 96;
            POINT pt{};
            if (ComputeCustomizeLinkRect(hWnd, rcFooter, rcLink, dpi) && GetCursorPos(&pt) && ScreenToClient(hWnd, &pt) && PtInRect(&rcLink, pt))
            {
                SetCursor(LoadCursorW(nullptr, IDC_HAND));
                return TRUE;
            }
        }
    }
    else if (uMsg == WM_LBUTTONDOWN)
    {
        if (!g_unloading && !HasSysLinkChild(hWnd))
        {
            RECT rcFooter{}, rcLink{};
            UINT dpi = 96;
            POINT pt{ static_cast<short>(LOWORD(lParam)), static_cast<short>(HIWORD(lParam)) };
            if (ComputeCustomizeLinkRect(hWnd, rcFooter, rcLink, dpi) && PtInRect(&rcLink, pt))
            {
                g_overflowLinkPressed = true;
                return 0;
            }
        }
    }
    else if (uMsg == WM_LBUTTONUP)
    {
        if (!g_unloading && g_overflowLinkPressed)
        {
            g_overflowLinkPressed = false;
            g_overflowLinkHovered = false;
            RECT rcFooter{}, rcLink{};
            UINT dpi = 96;
            POINT pt{ static_cast<short>(LOWORD(lParam)), static_cast<short>(HIWORD(lParam)) };
            if (!HasSysLinkChild(hWnd) && ComputeCustomizeLinkRect(hWnd, rcFooter, rcLink, dpi) && PtInRect(&rcLink, pt))
            {
                ShowWindow(hWnd, SW_HIDE);
                ShellExecuteW(nullptr, L"open", L"explorer.exe",
                    L"shell:::{26EE0668-A00A-44D7-9371-BEB064C98683}\\0\\::{05D7B0F4-2121-4EFF-BF6B-ED3F69B894D9}",
                    nullptr, SW_SHOWNORMAL);
                return 0;
            }
        }
    }
    else if (uMsg == WM_SHOWWINDOW)
    {
        if (!wParam)
        {
            g_overflowLinkHovered = false;
            g_overflowLinkPressed = false;
        }
    }
    else if (uMsg == WM_NCDESTROY)
    {
        g_overflowLinkHovered = false;
        g_overflowLinkPressed = false;
        std::lock_guard<std::mutex> lock(g_stateMutex);
        g_subclassedPopups.erase(hWnd);
    }
    return DefSubclassProc(hWnd, uMsg, wParam, lParam);
}

static void ApplyAeroPopupFrame(HWND hWnd)
{
    if (!hWnd || !IsWindow(hWnd) || !IsWindowOfCurrentProcess(hWnd))
        return;

    // Only apply WS_THICKFRAME | WS_DLGFRAME to NotifyIconOverflowWindow (never to layered TaskListThumbnailWnd).
    LONG_PTR required = WS_THICKFRAME | WS_DLGFRAME;
    LONG_PTR style = GetWindowLongPtrW(hWnd, GWL_STYLE);
    if ((style & required) != required)
    {
        SetWindowLongPtrW(hWnd, GWL_STYLE, style | required);
        SetWindowPos(hWnd, nullptr, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    DWMNCRENDERINGPOLICY policy = DWMNCRP_ENABLED;
    DwmSetWindowAttribute(hWnd, DWMWA_NCRENDERING_POLICY, &policy, sizeof(policy));

    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        if (g_subclassedPopups.find(hWnd) != g_subclassedPopups.end())
            return;
    }

    if (WindhawkUtils::SetWindowSubclassFromAnyThread(hWnd, AeroPopupSubclassProc, 0))
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        g_subclassedPopups.insert(hWnd);
    }
}

static HWND FindTaskListForTray(HWND hTray)
{
    wchar_t szClass[32]{};
    if (!GetClassNameW(hTray, szClass, ARRAYSIZE(szClass)))
        return nullptr;

    HWND hParent = nullptr;
    if (_wcsicmp(szClass, L"Shell_SecondaryTrayWnd") == 0)
    {
        hParent = FindWindowExW(hTray, nullptr, L"WorkerW", nullptr);
    }
    else
    {
        HWND hReBar = FindWindowExW(hTray, nullptr, L"ReBarWindow32", nullptr);
        hParent = hReBar ? FindWindowExW(hReBar, nullptr, L"MSTaskSwWClass", nullptr) : nullptr;
    }

    return hParent ? FindWindowExW(hParent, nullptr, L"MSTaskListWClass", nullptr) : nullptr;
}

static std::vector<HWND> EnumCurrentProcessTrayTaskLists()
{
    std::vector<HWND> out;
    DWORD curPid = GetCurrentProcessId();

    HWND hMain = FindWindowW(L"Shell_TrayWnd", nullptr);
    if (hMain)
    {
        DWORD pid = 0;
        GetWindowThreadProcessId(hMain, &pid);
        if (pid == curPid)
        {
            if (HWND hList = FindTaskListForTray(hMain))
                out.push_back(hList);
        }
    }

    HWND hSec = nullptr;
    while ((hSec = FindWindowExW(nullptr, hSec, L"Shell_SecondaryTrayWnd", nullptr)))
    {
        DWORD pid = 0;
        GetWindowThreadProcessId(hSec, &pid);
        if (pid != curPid)
            continue;
        if (HWND hList = FindTaskListForTray(hSec))
            out.push_back(hList);
    }
    return out;
}

static void CloseCachedTheme(HWND hList)
{
    HTHEME oldTheme = nullptr;
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        auto it = g_taskListThemes.find(hList);
        if (it != g_taskListThemes.end())
        {
            oldTheme = it->second;
            g_taskListThemes.erase(it);
        }
    }
    if (oldTheme)
        CloseThemeData(oldTheme);
}

static HTHEME GetTaskBandTheme(HWND hList)
{
    if (!hList || !IsWindow(hList))
        return nullptr;

    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        auto it = g_taskListThemes.find(hList);
        if (it != g_taskListThemes.end())
            return it->second;
    }

    HTHEME hTheme = OpenThemeData(hList, L"TaskBand2Composited::TaskBand2");
    if (!hTheme)
        return nullptr;

    std::lock_guard<std::mutex> lock(g_stateMutex);
    auto [it, inserted] = g_taskListThemes.emplace(hList, hTheme);
    if (!inserted)
    {
        CloseThemeData(hTheme);
        return it->second;
    }
    return hTheme;
}

static void PushTaskList(HWND hList)
{
    if (tl_depth < 8)
        tl_stackList[tl_depth++] = tl_currentTaskList;
    tl_currentTaskList = hList;
}

static void PopTaskList()
{
    if (tl_depth > 0)
        tl_currentTaskList = tl_stackList[--tl_depth];
    else
        tl_currentTaskList = nullptr;
}

static LRESULT CALLBACK TaskListSubclassProc(HWND hWnd, UINT uMsg, WPARAM wParam, LPARAM lParam, DWORD_PTR)
{
    if (uMsg == WM_PAINT || uMsg == WM_PRINTCLIENT)
    {
        PushTaskList(hWnd);
        LRESULT ret = DefSubclassProc(hWnd, uMsg, wParam, lParam);
        PopTaskList();
        return ret;
    }
    if (uMsg == WM_THEMECHANGED || uMsg == WM_DWMCOMPOSITIONCHANGED)
    {
        CloseCachedTheme(hWnd);
    }
    else if (uMsg == WM_NCDESTROY)
    {
        CloseCachedTheme(hWnd);
        std::lock_guard<std::mutex> lock(g_stateMutex);
        g_subclassedTaskLists.erase(hWnd);
    }
    return DefSubclassProc(hWnd, uMsg, wParam, lParam);
}

static void SubclassTaskListIfNew(HWND hList)
{
    if (!hList || !IsWindow(hList) || !IsWindowOfCurrentProcess(hList))
        return;

    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        if (g_subclassedTaskLists.find(hList) != g_subclassedTaskLists.end())
            return;
    }

    if (WindhawkUtils::SetWindowSubclassFromAnyThread(hList, TaskListSubclassProc, 0))
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        g_subclassedTaskLists.insert(hList);
    }
}

static HWND WINAPI CreateWindowExW_hook(
    DWORD dwExStyle, LPCWSTR lpClassName, LPCWSTR lpWindowName, DWORD dwStyle,
    int X, int Y, int nWidth, int nHeight, HWND hWndParent, HMENU hMenu, HINSTANCE hInstance, LPVOID lpParam)
{
    HWND hWnd = CreateWindowExW_orig(dwExStyle, lpClassName, lpWindowName, dwStyle, X, Y, nWidth, nHeight, hWndParent, hMenu, hInstance, lpParam);
    DWORD lastErr = GetLastError();

    if (!g_unloading && hWnd && lpClassName && ((ULONG_PTR)lpClassName & ~(ULONG_PTR)0xFFFF))
    {
        if (_wcsicmp(lpClassName, L"MSTaskListWClass") == 0)
            SubclassTaskListIfNew(hWnd);
        else if (_wcsicmp(lpClassName, L"NotifyIconOverflowWindow") == 0)
            ApplyAeroPopupFrame(hWnd);
        else if (_wcsicmp(lpClassName, L"TaskListThumbnailWnd") == 0
            || _wcsicmp(lpClassName, L"TaskListOverlayWnd") == 0
            || _wcsicmp(lpClassName, L"LauncherTipWnd") == 0)
            ApplyLightFlyoutAttributes(hWnd);
    }

    SetLastError(lastErr);
    return hWnd;
}

static void __cdecl CTaskBtnGroup__DrawBar_hook(void* pThis, HDC hDC, void* pRenderInfo, PBUTTONRENDERINFOSTATES pRenderStates)
{
    if (g_unloading || !pThis || !hDC || !pRenderInfo || !pRenderStates || !IsThemeActive())
    {
        CTaskBtnGroup__DrawBar_orig(pThis, hDC, pRenderInfo, pRenderStates);
        return;
    }

    HWND hList = tl_currentTaskList;
    HTHEME hTheme = GetTaskBandTheme(hList);
    if (!hTheme || !IsThemePartDefined(hTheme, 5, 1))
    {
        CTaskBtnGroup__DrawBar_orig(pThis, hDC, pRenderInfo, pRenderStates);
        return;
    }

    const RECT rcBtn = *reinterpret_cast<const RECT*>(reinterpret_cast<const char*>(pRenderInfo) + 4);
    if (rcBtn.right <= rcBtn.left || rcBtn.bottom <= rcBtn.top)
        return;

    const bool isActive = (pRenderStates->data[2] != 0);
    const bool isPressed = (pRenderStates->data[4] != 0);
    bool isHot = false;
    if (hList)
    {
        POINT pt{};
        if (GetCursorPos(&pt) && ScreenToClient(hList, &pt))
            isHot = (PtInRect(&rcBtn, pt) != FALSE);
    }

    const int groupType = CTaskBtnGroup_GetGroupType_orig ? CTaskBtnGroup_GetGroupType_orig(pThis) : 1;
    const int numItems = CTaskBtnGroup_GetNumItems_orig
        ? CTaskBtnGroup_GetNumItems_orig(pThis)
        : (groupType == 2 ? 0 : 1);
    const bool isPinned = (groupType == 2) || (numItems == 0 && !isActive);

    int partId = 5;
    int stateId = 1;
    if (isPinned)
    {
        // W7Aero-Redstone TaskBand2Composited::TaskBand2 part 5 states 8..10 represent transparent/hover/pressed unrunning items.
        stateId = isPressed ? 10 : (isHot ? 9 : 8);
    }
    else
    {
        if (numItems >= 3 && IsThemePartDefined(hTheme, 7, 1))
            partId = 7;
        else if (numItems == 2 && IsThemePartDefined(hTheme, 6, 1))
            partId = 6;

        if (isActive)
            stateId = isPressed ? 6 : (isHot ? 5 : 4);
        else
            stateId = isPressed ? 3 : (isHot ? 2 : 1);
    }

    RECT rcDraw = rcBtn;
    if ((rcDraw.right - rcDraw.left) > 8)
    {
        rcDraw.left += 1;
        rcDraw.right -= 1;
    }
    if ((rcDraw.bottom - rcDraw.top) > 26)
    {
        rcDraw.top += 1;
        rcDraw.bottom -= 1;
    }

    if (FAILED(DrawThemeBackground(hTheme, hDC, partId, stateId, &rcDraw, nullptr)))
        CTaskBtnGroup__DrawBar_orig(pThis, hDC, pRenderInfo, pRenderStates);
}

static void InvalidateAllTaskLists()
{
    for (HWND hList : EnumCurrentProcessTrayTaskLists())
        InvalidateRect(hList, nullptr, TRUE);
}

static void SubclassExistingPopups()
{
    HWND hWnd = nullptr;
    while ((hWnd = FindWindowExW(nullptr, hWnd, L"NotifyIconOverflowWindow", nullptr)))
        ApplyAeroPopupFrame(hWnd);
}

BOOL Wh_ModInit(void)
{
    auto lang = Wh_GetStringSetting(L"uiLanguage");
    g_uiLanguage = lang ? lang : L"";
    Wh_FreeStringSetting(lang);
    for (auto& c : g_uiLanguage)
        c = std::towlower(c);

    HMODULE hExplorer = GetModuleHandleW(nullptr);
    WindhawkUtils::SYMBOL_HOOK explorerExeHooks[] = {
        {
            {
                L"private: void __cdecl CTaskBtnGroup::_DrawBar(struct HDC__ *,struct BUTTONRENDERINFO const &,struct BUTTONRENDERINFOSTATES const &)",
                L"private: void __cdecl CTaskBtnGroup::_DrawBar(struct HDC__ * __ptr64,struct BUTTONRENDERINFO const & __ptr64,struct BUTTONRENDERINFOSTATES const & __ptr64)"
            },
            reinterpret_cast<void**>(&CTaskBtnGroup__DrawBar_orig),
            reinterpret_cast<void*>(CTaskBtnGroup__DrawBar_hook),
            false
        },
        {
            {
                L"public: virtual enum eTBGROUPTYPE __cdecl CTaskBtnGroup::GetGroupType(void)",
                L"public: virtual enum eTBGROUPTYPE __cdecl CTaskBtnGroup::GetGroupType(void) __ptr64"
            },
            reinterpret_cast<void**>(&CTaskBtnGroup_GetGroupType_orig),
            nullptr,
            true
        },
        {
            {
                L"public: virtual int __cdecl CTaskBtnGroup::GetNumItems(void)",
                L"public: virtual int __cdecl CTaskBtnGroup::GetNumItems(void) __ptr64"
            },
            reinterpret_cast<void**>(&CTaskBtnGroup_GetNumItems_orig),
            nullptr,
            true
        }
    };

    if (!WindhawkUtils::HookSymbols(hExplorer, explorerExeHooks, ARRAYSIZE(explorerExeHooks)))
        return FALSE;

    if (!WindhawkUtils::SetFunctionHook(
        reinterpret_cast<void*>(CreateWindowExW),
        reinterpret_cast<void*>(CreateWindowExW_hook),
        reinterpret_cast<void**>(&CreateWindowExW_orig)))
    {
        return FALSE;
    }

    HMODULE hUxTheme = GetModuleHandleW(L"uxtheme.dll");
    if (!hUxTheme)
        hUxTheme = LoadLibraryW(L"uxtheme.dll");
    if (hUxTheme)
    {
        WindhawkUtils::SetFunctionHook(
            reinterpret_cast<void*>(GetProcAddress(hUxTheme, "OpenThemeData")),
            reinterpret_cast<void*>(OpenThemeData_hook),
            reinterpret_cast<void**>(&OpenThemeData_orig));
        if (auto pOpenEx = GetProcAddress(hUxTheme, "OpenThemeDataEx"))
        {
            WindhawkUtils::SetFunctionHook(
                reinterpret_cast<void*>(pOpenEx),
                reinterpret_cast<void*>(OpenThemeDataEx_hook),
                reinterpret_cast<void**>(&OpenThemeDataEx_orig));
        }
        if (auto pOpenForDpi = GetProcAddress(hUxTheme, "OpenThemeDataForDpi"))
        {
            WindhawkUtils::SetFunctionHook(
                reinterpret_cast<void*>(pOpenForDpi),
                reinterpret_cast<void*>(OpenThemeDataForDpi_hook),
                reinterpret_cast<void**>(&OpenThemeDataForDpi_orig));
        }
        WindhawkUtils::SetFunctionHook(
            reinterpret_cast<void*>(GetProcAddress(hUxTheme, "CloseThemeData")),
            reinterpret_cast<void*>(CloseThemeData_hook),
            reinterpret_cast<void**>(&CloseThemeData_orig));
        WindhawkUtils::SetFunctionHook(
            reinterpret_cast<void*>(GetProcAddress(hUxTheme, "DrawThemeBackground")),
            reinterpret_cast<void*>(DrawThemeBackground_hook),
            reinterpret_cast<void**>(&DrawThemeBackground_orig));
        WindhawkUtils::SetFunctionHook(
            reinterpret_cast<void*>(GetProcAddress(hUxTheme, "DrawThemeBackgroundEx")),
            reinterpret_cast<void*>(DrawThemeBackgroundEx_hook),
            reinterpret_cast<void**>(&DrawThemeBackgroundEx_orig));
        if (auto pDrawTextEx = GetProcAddress(hUxTheme, "DrawThemeTextEx"))
        {
            WindhawkUtils::SetFunctionHook(
                reinterpret_cast<void*>(pDrawTextEx),
                reinterpret_cast<void*>(DrawThemeTextEx_hook),
                reinterpret_cast<void**>(&DrawThemeTextEx_orig));
        }
        AllowDarkModeForWindow_fn = reinterpret_cast<AllowDarkModeForWindow_t>(
            GetProcAddress(hUxTheme, MAKEINTRESOURCEA(133)));
    }
    if (HMODULE hUser32 = GetModuleHandleW(L"user32.dll"))
    {
        if (auto pSetWca = GetProcAddress(hUser32, "SetWindowCompositionAttribute"))
        {
            WindhawkUtils::SetFunctionHook(
                reinterpret_cast<void*>(pSetWca),
                reinterpret_cast<void*>(SetWindowCompositionAttribute_hook),
                reinterpret_cast<void**>(&SetWindowCompositionAttribute_orig));
        }
    }

    for (HWND hList : EnumCurrentProcessTrayTaskLists())
        SubclassTaskListIfNew(hList);
    SubclassExistingPopups();

    return TRUE;
}

void Wh_ModAfterInit(void)
{
    InvalidateAllTaskLists();
}

void Wh_ModUninit(void)
{
    g_unloading = true;
    std::unordered_set<HWND> taskLists;
    std::unordered_map<HWND, HTHEME> themes;
    std::unordered_set<HWND> popups;
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        taskLists.swap(g_subclassedTaskLists);
        themes.swap(g_taskListThemes);
        popups.swap(g_subclassedPopups);
        g_extendedUiThemes.clear();
    }
    for (HWND hList : taskLists)
        WindhawkUtils::RemoveWindowSubclassFromAnyThread(hList, TaskListSubclassProc);
    for (HWND hPopup : popups)
        WindhawkUtils::RemoveWindowSubclassFromAnyThread(hPopup, AeroPopupSubclassProc);
    for (const auto& [_, hTheme] : themes)
    {
        if (hTheme)
            CloseThemeData(hTheme);
    }
    InvalidateAllTaskLists();
}
