// Original WinMim code, GPL-3.0. Windows 10 LTSC 2021 lab profile.
// No r8p implementation is used here.
#define _WIN32_WINNT 0x0A00
#include <windows.h>
#include <shellapi.h>
#include <shlobj.h>
#include <string>
#include <cwctype>

using ExecuteEx = BOOL(WINAPI*)(SHELLEXECUTEINFOW*);
using Execute = HINSTANCE(WINAPI*)(HWND,LPCWSTR,LPCWSTR,LPCWSTR,LPCWSTR,INT);
ExecuteEx originalEx=nullptr;
Execute original=nullptr;
using LoadMenuFn=HMENU(WINAPI*)(HINSTANCE,LPCWSTR);
LoadMenuFn originalLoadMenu=nullptr;
std::wstring controller;
bool useOwnTaskbarDialog=true;
bool useXpControlPanel=false;
HANDLE themeWatcherThread=nullptr;
HWND themeWatcherWindow=nullptr;
constexpr UINT_PTR kThemeSyncTimerId=1;

void LaunchXpThemeSync() {
    if(controller.empty() || GetFileAttributesW(controller.c_str())==INVALID_FILE_ATTRIBUTES)return;
    std::wstring cmd=L"\""+controller+L"\" --sync-xp-theme";
    STARTUPINFOW si{sizeof(si)};
    PROCESS_INFORMATION pi{};
    if(CreateProcessW(controller.c_str(),cmd.data(),nullptr,nullptr,FALSE,CREATE_NO_WINDOW,nullptr,nullptr,&si,&pi)) {
        CloseHandle(pi.hThread);
        CloseHandle(pi.hProcess);
    }
}

LRESULT CALLBACK ThemeWatcherProc(HWND hwnd,UINT msg,WPARAM wParam,LPARAM lParam) {
    if(msg==WM_THEMECHANGED) {
        SetTimer(hwnd,kThemeSyncTimerId,500,nullptr);
        return 0;
    }
    if(msg==WM_TIMER && wParam==kThemeSyncTimerId) {
        KillTimer(hwnd,kThemeSyncTimerId);
        LaunchXpThemeSync();
        return 0;
    }
    if(msg==WM_CLOSE) {
        DestroyWindow(hwnd);
        return 0;
    }
    if(msg==WM_DESTROY) {
        PostQuitMessage(0);
        return 0;
    }
    return DefWindowProcW(hwnd,msg,wParam,lParam);
}

DWORD WINAPI ThemeWatcherMain(LPVOID) {
    HINSTANCE inst=GetModuleHandleW(nullptr);
    WNDCLASSW wc{};
    wc.lpfnWndProc=ThemeWatcherProc;
    wc.hInstance=inst;
    wc.lpszClassName=L"WinMimThemeSyncWatcher";
    RegisterClassW(&wc);
    // Must be a hidden top-level window (not HWND_MESSAGE) to receive broadcast WM_THEMECHANGED.
    HWND hwnd=CreateWindowExW(0,wc.lpszClassName,L"",WS_OVERLAPPED,0,0,0,0,nullptr,nullptr,inst,nullptr);
    themeWatcherWindow=hwnd;
    if(hwnd) {
        MSG msg{};
        while(GetMessageW(&msg,nullptr,0,0)>0) {
            TranslateMessage(&msg);
            DispatchMessageW(&msg);
        }
    }
    themeWatcherWindow=nullptr;
    UnregisterClassW(wc.lpszClassName,inst);
    return 0;
}

bool IsExplorerProcess() {
    wchar_t path[MAX_PATH]{};
    DWORD n=GetModuleFileNameW(nullptr,path,MAX_PATH);
    if(n==0 || n>=MAX_PATH)return false;
    std::wstring s(path,n);
    for(auto& c:s)c=std::towlower(c);
    const std::wstring suffix=L"\\explorer.exe";
    return s.size()>=suffix.size() && s.compare(s.size()-suffix.size(),suffix.size(),suffix)==0;
}

void CleanTaskbarMenu(HMENU menu) {
    for(int position=GetMenuItemCount(menu)-1;position>=0;--position) {
        wchar_t label[256]{};MENUITEMINFOW item{sizeof(item)};
        item.fMask=MIIM_STRING|MIIM_SUBMENU;item.dwTypeData=label;item.cch=256;
        if(!GetMenuItemInfoW(menu,position,TRUE,&item))continue;
        std::wstring text;
        for(wchar_t c:std::wstring(label))if(c!=L'&')text+=std::towlower(c);
        bool modern=text==L"search" || text==L"поиск" || text.find(L"cortana")!=std::wstring::npos
            || text.find(L"кортана")!=std::wstring::npos || text.find(L"task view")!=std::wstring::npos
            || text.find(L"просмотра задач")!=std::wstring::npos || text.find(L"windows ink")!=std::wstring::npos
            || text.find(L"people")!=std::wstring::npos || text.find(L"люди")!=std::wstring::npos
            || text.find(L"news and interests")!=std::wstring::npos || text.find(L"новости и интересы")!=std::wstring::npos;
        if(modern){DeleteMenu(menu,position,MF_BYPOSITION);continue;}
        if(text.find(L"taskbar settings")!=std::wstring::npos || text.find(L"параметры панели задач")!=std::wstring::npos) {
            wchar_t russian[]=L"Свойства",english[]=L"Properties";
            MENUITEMINFOW replacement{sizeof(replacement)};replacement.fMask=MIIM_STRING;
            replacement.dwTypeData=text.find(L"taskbar settings")!=std::wstring::npos?english:russian;
            SetMenuItemInfoW(menu,position,TRUE,&replacement);
        }
        if(item.hSubMenu)CleanTaskbarMenu(item.hSubMenu);
    }
    bool previousSeparator=true;
    for(int position=0;position<GetMenuItemCount(menu);) {
        MENUITEMINFOW item{sizeof(item)};item.fMask=MIIM_FTYPE;
        if(!GetMenuItemInfoW(menu,position,TRUE,&item))break;
        bool separator=(item.fType&MFT_SEPARATOR)!=0;
        if(separator && (previousSeparator || position==GetMenuItemCount(menu)-1)){DeleteMenu(menu,position,MF_BYPOSITION);continue;}
        previousSeparator=separator;++position;
    }
}
HMENU WINAPI LoadMenuHook(HINSTANCE instance,LPCWSTR name) {
    HMENU menu=originalLoadMenu(instance,name);
    if(menu && instance==GetModuleHandleW(L"explorer.exe") && IS_INTRESOURCE(name) && reinterpret_cast<ULONG_PTR>(name)==205)
        CleanTaskbarMenu(menu);
    return menu;
}

struct Destination { LPCWSTR file=nullptr; LPCWSTR arguments=nullptr; };
std::wstring TrimLower(LPCWSTR s) {
    if(!s)return L"";
    std::wstring r(s);
    while(!r.empty() && (r.front()==L' ' || r.front()==L'\t' || r.front()==L'"'))r.erase(r.begin());
    while(!r.empty() && (r.back()==L' ' || r.back()==L'\t' || r.back()==L'"'))r.pop_back();
    for(auto& c:r)c=std::towlower(c);
    return r;
}
bool EndsWith(const std::wstring& s,const std::wstring& suffix) {
    return s.size()>=suffix.size() && s.compare(s.size()-suffix.size(),suffix.size(),suffix)==0;
}
bool IsControlPanelRootClsid(const std::wstring& s) {
    return s==L"shell:::{26ee0668-a00a-44d7-9371-beb064c98683}"
        || s==L"::{26ee0668-a00a-44d7-9371-beb064c98683}"
        || s==L"shell:::{21ec2020-3aea-1069-a2dd-08002b30309d}"
        || s==L"::{21ec2020-3aea-1069-a2dd-08002b30309d}"
        || s==L"shell:::{5399e694-6ce5-4d6c-8fce-1d8870fdcba0}"
        || s==L"::{5399e694-6ce5-4d6c-8fce-1d8870fdcba0}";
}
Destination Route(LPCWSTR file,LPCWSTR arguments=nullptr) {
    if(!file)return {};
    std::wstring uri=TrimLower(file);
    std::wstring argsTrimmed=TrimLower(arguments);
    if(useXpControlPanel && !controller.empty() && GetFileAttributesW(controller.c_str())!=INVALID_FILE_ATTRIBUTES) {
        if(argsTrimmed.empty() && (uri==L"control" || uri==L"control.exe" || EndsWith(uri,L"\\control.exe") || IsControlPanelRootClsid(uri) || uri==L"ms-settings:"))
            return {controller.c_str(),L"--control-panel"};
        if((uri==L"explorer" || uri==L"explorer.exe" || EndsWith(uri,L"\\explorer.exe")) && IsControlPanelRootClsid(argsTrimmed))
            return {controller.c_str(),L"--control-panel"};
    }
    auto query=uri.find(L'?');if(query!=std::wstring::npos)uri.resize(query);
    // Exact routes only. Unknown settings pages retain their Windows behavior.
    if(uri==L"ms-settings:taskbar") {
        if(!useOwnTaskbarDialog)return {};
        if(controller.empty() || GetFileAttributesW(controller.c_str())==INVALID_FILE_ATTRIBUTES)return {};
        return {controller.c_str(),L"--taskbar-properties"};
    }
    if(uri==L"ms-settings:sound")return {L"control.exe",L"mmsys.cpl"};
    if(uri==L"ms-settings:dateandtime")return {L"control.exe",L"timedate.cpl"};
    if(uri==L"ms-settings:network" || uri==L"ms-settings:network-status" || uri==L"ms-settings:network-ethernet" || uri==L"ms-settings:network-wifi")
        return {L"control.exe",L"/name Microsoft.NetworkAndSharingCenter"};
    if(uri==L"ms-settings:appsfeatures")return {L"control.exe",L"appwiz.cpl"};
    if(uri==L"ms-settings:notifications")return {L"explorer.exe",L"shell:::{05D7B0F4-2121-4EFF-BF6B-ED3F69B894D9}"};
    if(uri==L"ms-settings:themes" || uri==L"ms-settings:personalization" || uri==L"ms-settings:personalization-background" || uri==L"ms-settings:personalization-colors" || uri==L"ms-settings:personalization-start")
        return {L"explorer.exe",L"shell:::{ED834ED6-4B5A-4bfe-8F11-A626DCB6A921}"};
    if(uri==L"ms-settings:display") {
        if(!controller.empty() && GetFileAttributesW(controller.c_str())!=INVALID_FILE_ATTRIBUTES)
            return {controller.c_str(),L"--display-properties 4"};
        return {L"control.exe",L"desk.cpl"};
    }
    if(uri==L"ms-settings:defaultapps")return {L"control.exe",L"/name Microsoft.DefaultPrograms"};
    if(uri==L"ms-settings:easeofaccess-mousepointer" || uri==L"ms-settings:mousetouchpad")return {L"control.exe",L"main.cpl"};
    if(uri==L"ms-settings:regionlanguage" || uri==L"ms-settings:regionformatting")return {L"control.exe",L"intl.cpl"};
    if(uri==L"ms-settings:accounts" || uri==L"ms-settings:yourinfo")return {L"control.exe",L"/name Microsoft.UserAccounts"};
    if(uri==L"ms-settings:powersleep")return {L"control.exe",L"powercfg.cpl"};
    if(uri==L"ms-settings:printers")return {L"control.exe",L"/name Microsoft.DevicesAndPrinters"};
    if(uri==L"ms-settings:about")return {L"control.exe",L"sysdm.cpl"};
    return {};
}
BOOL WINAPI ExecuteExHook(SHELLEXECUTEINFOW* info) {
    if(info && (!info->lpVerb || !_wcsicmp(info->lpVerb,L"open"))) {
        Destination route = info->lpFile ? Route(info->lpFile,info->lpParameters) : Destination{};
        if(!route.file && useXpControlPanel && (info->fMask & (SEE_MASK_IDLIST|SEE_MASK_INVOKEIDLIST))!=0 && info->lpIDList
           && !controller.empty() && GetFileAttributesW(controller.c_str())!=INVALID_FILE_ATTRIBUTES) {
            PWSTR parsed=nullptr;
            if(SUCCEEDED(SHGetNameFromIDList(reinterpret_cast<PCIDLIST_ABSOLUTE>(info->lpIDList),SIGDN_DESKTOPABSOLUTEPARSING,&parsed)) && parsed) {
                std::wstring lowerParsed=TrimLower(parsed);
                CoTaskMemFree(parsed);
                if(IsControlPanelRootClsid(lowerParsed))
                    route={controller.c_str(),L"--control-panel"};
            }
        }
        if(route.file) {
            auto copy=*info;
            copy.lpFile=route.file;copy.lpParameters=route.arguments;
            // The replacement is a file path, never a caller-supplied PIDL.
            copy.fMask&=~(SEE_MASK_INVOKEIDLIST|SEE_MASK_IDLIST);
            copy.lpIDList=nullptr;
            BOOL result=originalEx(&copy);
            if(result){info->hInstApp=copy.hInstApp;info->hProcess=copy.hProcess;return TRUE;}
        }
    }
    return originalEx(info);
}
HINSTANCE WINAPI ExecuteHook(HWND window,LPCWSTR verb,LPCWSTR file,LPCWSTR arguments,LPCWSTR directory,INT show) {
    auto route=(!verb || !_wcsicmp(verb,L"open"))?Route(file,arguments):Destination{};
    if(route.file) {
        HINSTANCE result=original(window,verb,route.file,route.arguments,directory,show);
        if(reinterpret_cast<INT_PTR>(result)>32)return result;
    }
    return original(window,verb,file,arguments,directory,show);
}
BOOL Wh_ModInit() {
    useOwnTaskbarDialog=Wh_GetIntSetting(L"useOwnTaskbarDialog")!=0;
    useXpControlPanel=Wh_GetIntSetting(L"useXpControlPanel")!=0;
    auto setting=Wh_GetStringSetting(L"controller");controller=setting;Wh_FreeStringSetting(setting);
    // A missing controller only disables the taskbar route; all other exact routes remain useful.
    auto shell=GetModuleHandleW(L"shell32.dll");
    if(!shell)shell=LoadLibraryW(L"shell32.dll");
    if(!shell)return FALSE;
    bool ok = Wh_SetFunctionHook(reinterpret_cast<void*>(GetProcAddress(shell,"ShellExecuteExW")),reinterpret_cast<void*>(ExecuteExHook),reinterpret_cast<void**>(&originalEx))
        && Wh_SetFunctionHook(reinterpret_cast<void*>(GetProcAddress(shell,"ShellExecuteW")),reinterpret_cast<void*>(ExecuteHook),reinterpret_cast<void**>(&original))
        && Wh_SetFunctionHook(reinterpret_cast<void*>(LoadMenuW),reinterpret_cast<void*>(LoadMenuHook),reinterpret_cast<void**>(&originalLoadMenu));
    if(ok && IsExplorerProcess() && !controller.empty()) {
        themeWatcherThread=CreateThread(nullptr,0,ThemeWatcherMain,nullptr,0,nullptr);
    }
    return ok;
}

void Wh_ModUninit() {
    if(themeWatcherWindow) {
        PostMessageW(themeWatcherWindow,WM_CLOSE,0,0);
    }
    if(themeWatcherThread) {
        WaitForSingleObject(themeWatcherThread,2000);
        CloseHandle(themeWatcherThread);
        themeWatcherThread=nullptr;
    }
}
