// ==WindhawkMod==
// @id              winmim-seven-taskbar
// @name            WinMim: Windows 7 Aero taskbar buttons
// @description     Renders Windows 7 Aero glossy taskbar buttons using TaskBand2Composited, fixes thumbnail close-bar overlap, and applies Aero glass frames to taskbar popups.
// @version         0.2.0
// @author          WinMim contributors
// @license         GPL-3.0
// @include         explorer.exe
// @architecture    x86-64
// @compilerOptions -luxtheme -ldwmapi -lcomctl32 -lgdi32 -luser32
// ==/WindhawkMod==

#include <windows.h>
#include <commctrl.h>
#include <dwmapi.h>
#include <uxtheme.h>
#include <windhawk_utils.h>
#include <atomic>
#include <cwctype>
#include <mutex>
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
using OpenThemeDataForDpi_t = HTHEME(WINAPI*)(HWND, LPCWSTR, UINT);
using CloseThemeData_t = HRESULT(WINAPI*)(HTHEME);
using DrawThemeBackground_t = HRESULT(WINAPI*)(HTHEME, HDC, int, int, LPCRECT, LPCRECT);
using DrawThemeBackgroundEx_t = HRESULT(WINAPI*)(HTHEME, HDC, int, int, LPCRECT, const DTBGOPTS*);

static CTaskBtnGroup__DrawBar_t CTaskBtnGroup__DrawBar_orig = nullptr;
static CTaskBtnGroup_GetGroupType_t CTaskBtnGroup_GetGroupType_orig = nullptr;
static CTaskBtnGroup_GetNumItems_t CTaskBtnGroup_GetNumItems_orig = nullptr;
static CreateWindowExW_t CreateWindowExW_orig = nullptr;
static OpenThemeData_t OpenThemeData_orig = nullptr;
static OpenThemeDataForDpi_t OpenThemeDataForDpi_orig = nullptr;
static CloseThemeData_t CloseThemeData_orig = nullptr;
static DrawThemeBackground_t DrawThemeBackground_orig = nullptr;
static DrawThemeBackgroundEx_t DrawThemeBackgroundEx_orig = nullptr;

static std::atomic_bool g_unloading{false};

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

static HTHEME WINAPI OpenThemeData_hook(HWND hwnd, LPCWSTR pszClassList)
{
    HTHEME hTheme = OpenThemeData_orig(hwnd, pszClassList);
    if (!g_unloading && hTheme)
        TrackExtendedUiTheme(hTheme, pszClassList);
    return hTheme;
}

static HTHEME WINAPI OpenThemeDataForDpi_hook(HWND hwnd, LPCWSTR pszClassList, UINT dpi)
{
    HTHEME hTheme = OpenThemeDataForDpi_orig(hwnd, pszClassList, dpi);
    if (!g_unloading && hTheme)
        TrackExtendedUiTheme(hTheme, pszClassList);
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
    // In W7Aero-Redstone\style.msstyles, TaskbandExtendedUI part 12 is a CloseCaption glyph
    // sprite rather than Win10's ShadowTop; skip drawing it across the full thumbnail top edge.
    if (!g_unloading && iPartId == 12 && IsExtendedUiTheme(hTheme))
        return S_OK;
    return DrawThemeBackground_orig(hTheme, hdc, iPartId, iStateId, pRect, pClipRect);
}

static HRESULT WINAPI DrawThemeBackgroundEx_hook(
    HTHEME hTheme, HDC hdc, int iPartId, int iStateId, LPCRECT pRect, const DTBGOPTS* pOptions)
{
    if (!g_unloading && iPartId == 12 && IsExtendedUiTheme(hTheme))
        return S_OK;
    return DrawThemeBackgroundEx_orig(hTheme, hdc, iPartId, iStateId, pRect, pOptions);
}

static LRESULT CALLBACK AeroPopupSubclassProc(
    HWND hWnd, UINT uMsg, WPARAM wParam, LPARAM lParam, DWORD_PTR)
{
    if (uMsg == WM_NCHITTEST)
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
    else if (uMsg == WM_NCDESTROY)
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        g_subclassedPopups.erase(hWnd);
    }
    return DefSubclassProc(hWnd, uMsg, wParam, lParam);
}

static void ApplyAeroPopupFrame(HWND hWnd)
{
    if (!hWnd || !IsWindow(hWnd) || !IsWindowOfCurrentProcess(hWnd))
        return;

    LONG_PTR style = GetWindowLongPtrW(hWnd, GWL_STYLE);
    if ((style & WS_THICKFRAME) == 0)
        SetWindowLongPtrW(hWnd, GWL_STYLE, style | WS_THICKFRAME);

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
        else if (_wcsicmp(lpClassName, L"TaskListThumbnailWnd") == 0 ||
                 _wcsicmp(lpClassName, L"NotifyIconOverflowWindow") == 0)
            ApplyAeroPopupFrame(hWnd);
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
    for (LPCWSTR cls : {L"TaskListThumbnailWnd", L"NotifyIconOverflowWindow"})
    {
        HWND hWnd = nullptr;
        while ((hWnd = FindWindowExW(nullptr, hWnd, cls, nullptr)))
            ApplyAeroPopupFrame(hWnd);
    }
}

BOOL Wh_ModInit(void)
{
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
