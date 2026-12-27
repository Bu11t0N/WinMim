// Original WinMim code, GPL-3.0. Windows 10 LTSC 2021 lab profile.
// No r8p implementation is used here.
#define _WIN32_WINNT 0x0A00
#include <windows.h>
#include <commctrl.h>
#include <shellapi.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <uxtheme.h>
#include <atomic>
#include <string>
#include <vector>
#include <cwctype>

#ifndef OAIF_ALLOW_REGISTRATION
#define OAIF_ALLOW_REGISTRATION 0x00000001
#endif
#ifndef OAIF_REGISTER_EXT
#define OAIF_REGISTER_EXT       0x00000002
#endif
#ifndef OAIF_EXEC
#define OAIF_EXEC               0x00000004
#endif

using ExecuteEx = BOOL(WINAPI*)(SHELLEXECUTEINFOW*);
using Execute = HINSTANCE(WINAPI*)(HWND,LPCWSTR,LPCWSTR,LPCWSTR,LPCWSTR,INT);
ExecuteEx originalEx=nullptr;
Execute original=nullptr;
using TrackPopupMenuExFn=BOOL(WINAPI*)(HMENU,UINT,int,int,HWND,LPTPMPARAMS);
TrackPopupMenuExFn originalTrackPopupMenuEx=nullptr;
using TrackPopupMenuFn=BOOL(WINAPI*)(HMENU,UINT,int,int,int,HWND,const RECT*);
TrackPopupMenuFn originalTrackPopupMenu=nullptr;
using NtUserTrackPopupMenuExFn=BOOL(WINAPI*)(HMENU,UINT,int,int,HWND,LPTPMPARAMS);
NtUserTrackPopupMenuExFn originalNtUserTrackPopupMenuEx=nullptr;
using CreateWindowExWFn=HWND(WINAPI*)(DWORD,LPCWSTR,LPCWSTR,DWORD,int,int,int,int,HWND,HMENU,HINSTANCE,LPVOID);
CreateWindowExWFn originalCreateWindowExW=nullptr;
using DrawThemeTextExFn=HRESULT(WINAPI*)(HTHEME,HDC,int,int,LPCWSTR,int,DWORD,LPRECT,const DTTOPTS*);
DrawThemeTextExFn originalDrawThemeTextEx=nullptr;
using DrawTextWFn=int(WINAPI*)(HDC,LPCWSTR,int,LPRECT,UINT);
DrawTextWFn originalDrawTextW=nullptr;
using AlphaBlendFn=BOOL(WINAPI*)(HDC,int,int,int,int,HDC,int,int,int,int,BLENDFUNCTION);
AlphaBlendFn originalGdiAlphaBlend=nullptr;
AlphaBlendFn originalMsimgAlphaBlend=nullptr;

std::wstring controller;
bool useOwnTaskbarDialog=true;
bool enableXpStartFooter=false;
std::wstring uiLanguage;

HANDLE themeWatcherThread=nullptr;
std::atomic<HWND> g_themeWatcherWindow{nullptr};
std::atomic<bool> g_unloading{false};
constexpr UINT_PTR kThemeSyncTimerId=1;

constexpr UINT_PTR kXpFooterSubclassId=0x574D5850;
constexpr UINT_PTR kXpSubmenuSubclassId=0x574D5851;
CRITICAL_SECTION footerLock;
bool footerLockInitialized=false;
struct RightIconSlot {
    int centerY=0;
    const wchar_t* iconKey=nullptr;
};
struct FooterWindowState {
    HWND hwnd=nullptr;
    int hotButton=0;
    int crispRepaintCount=0;
    int allProgramsTextRight=0;
    std::vector<RightIconSlot> rightIconSlots;
};
struct CachedBoldFont {
    LONG height=0;
    std::wstring face;
    HFONT font=nullptr;
};
struct CachedAssetIcon {
    const wchar_t* key=nullptr;
    int size=0;
    HICON icon=nullptr;
};
struct XpRootPaintContext {
    bool active=false;
    HWND hwnd=nullptr;
    UINT dpi=96;
    int clientW=0;
    int clientH=0;
    int dividerX=190;
    int headerBottom=65;
    int footerTop=0;
    bool needsCrispRepaint=false;
    int allProgramsTextRight=0;
};
std::vector<FooterWindowState> footerWindows;
std::vector<HWND> submenuWindows;
std::vector<CachedBoldFont> cachedBoldFonts;
std::vector<CachedAssetIcon> cachedRightIcons;
thread_local XpRootPaintContext g_xpPaintCtx{};
thread_local bool tl_inXpHook=false;
HICON cachedLogoffIcon=nullptr;
HICON cachedShutdownIcon=nullptr;
int cachedIconSize=0;

void LaunchXpThemeSync() {
    if(g_unloading.load(std::memory_order_acquire))return;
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
        if(!g_unloading.load(std::memory_order_acquire))
            SetTimer(hwnd,kThemeSyncTimerId,500,nullptr);
        return 0;
    }
    if(msg==WM_TIMER && wParam==kThemeSyncTimerId) {
        KillTimer(hwnd,kThemeSyncTimerId);
        if(!g_unloading.load(std::memory_order_acquire))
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
    g_themeWatcherWindow.store(hwnd,std::memory_order_release);
    if(hwnd) {
        if(g_unloading.load(std::memory_order_acquire)) {
            DestroyWindow(hwnd);
        } else {
            MSG msg{};
            while(GetMessageW(&msg,nullptr,0,0)>0) {
                TranslateMessage(&msg);
                DispatchMessageW(&msg);
            }
        }
    }
    g_themeWatcherWindow.store(nullptr,std::memory_order_release);
    UnregisterClassW(wc.lpszClassName,inst);
    return 0;
}

std::wstring LowerExePath() {
    wchar_t path[MAX_PATH]{};
    DWORD n=GetModuleFileNameW(nullptr,path,MAX_PATH);
    if(n==0 || n>=MAX_PATH)return L"";
    std::wstring s(path,n);
    for(auto& c:s)c=std::towlower(c);
    return s;
}

bool EndsWith(const std::wstring& s,const std::wstring& suffix) {
    return s.size()>=suffix.size() && s.compare(s.size()-suffix.size(),suffix.size(),suffix)==0;
}

bool IsExplorerProcess() {
    return EndsWith(LowerExePath(),L"\\explorer.exe");
}

bool IsStartMenuHostProcess() {
    std::wstring s=LowerExePath();
    return EndsWith(s,L"\\explorer.exe") || EndsWith(s,L"\\startmenu.exe");
}

bool UseRussianLabels() {
    if(uiLanguage==L"ru")return true;
    if(uiLanguage==L"en")return false;
    return PRIMARYLANGID(GetUserDefaultUILanguage())==LANG_RUSSIAN;
}

UINT WindowDpi(HWND hwnd) {
    using GetDpiForWindowFn=UINT(WINAPI*)(HWND);
    static auto fn=reinterpret_cast<GetDpiForWindowFn>(
        GetProcAddress(GetModuleHandleW(L"user32.dll"),"GetDpiForWindow"));
    if(fn && hwnd) {
        UINT dpi=fn(hwnd);
        if(dpi>=72)return dpi;
    }
    return 96;
}

HICON LoadPackAssetIcon(const wchar_t* fileName,int shellFallbackIdx,int iconSize) {
    wchar_t localAppData[MAX_PATH]{};
    DWORD n=GetEnvironmentVariableW(L"LOCALAPPDATA",localAppData,MAX_PATH);
    if(n>0 && n<MAX_PATH) {
        std::wstring assetPath=std::wstring(localAppData)+L"\\AeroForge\\Classic95\\Assets\\"+fileName;
        HICON h=reinterpret_cast<HICON>(LoadImageW(nullptr,assetPath.c_str(),IMAGE_ICON,iconSize,iconSize,LR_LOADFROMFILE));
        if(h)return h;
    }
    HICON largeIco=nullptr,smallIco=nullptr;
    if(ExtractIconExW(L"shell32.dll",shellFallbackIdx,&largeIco,&smallIco,1)>0) {
        HICON chosen=(iconSize<=20 && smallIco)?smallIco:(largeIco?largeIco:smallIco);
        if(largeIco && largeIco!=chosen)DestroyIcon(largeIco);
        if(smallIco && smallIco!=chosen)DestroyIcon(smallIco);
        return chosen;
    }
    return nullptr;
}

void EnsureFooterIcons(int iconSize) {
    if(cachedIconSize!=iconSize) {
        if(cachedLogoffIcon){DestroyIcon(cachedLogoffIcon);cachedLogoffIcon=nullptr;}
        if(cachedShutdownIcon){DestroyIcon(cachedShutdownIcon);cachedShutdownIcon=nullptr;}
        cachedIconSize=iconSize;
    }
    if(!cachedLogoffIcon)cachedLogoffIcon=LoadPackAssetIcon(L"logoff.ico",44,iconSize);
    if(!cachedShutdownIcon)cachedShutdownIcon=LoadPackAssetIcon(L"shutdown.ico",27,iconSize);
}

int GetFooterHotButton(HWND hwnd) {
    if(!footerLockInitialized)return 0;
    EnterCriticalSection(&footerLock);
    int hot=0;
    for(const auto& item:footerWindows) {
        if(item.hwnd==hwnd){hot=item.hotButton;break;}
    }
    LeaveCriticalSection(&footerLock);
    return hot;
}

void SetFooterHotButton(HWND hwnd,int hot) {
    if(!footerLockInitialized)return;
    EnterCriticalSection(&footerLock);
    for(auto& item:footerWindows) {
        if(item.hwnd==hwnd){item.hotButton=hot;break;}
    }
    LeaveCriticalSection(&footerLock);
}

void SetAllProgramsTextRight(HWND hwnd,int rightX) {
    if(!footerLockInitialized || rightX<=0)return;
    EnterCriticalSection(&footerLock);
    for(auto& item:footerWindows) {
        if(item.hwnd==hwnd){item.allProgramsTextRight=rightX;break;}
    }
    LeaveCriticalSection(&footerLock);
}

int GetAllProgramsTextRight(HWND hwnd) {
    if(!footerLockInitialized)return 0;
    int val=0;
    EnterCriticalSection(&footerLock);
    for(const auto& item:footerWindows) {
        if(item.hwnd==hwnd){val=item.allProgramsTextRight;break;}
    }
    LeaveCriticalSection(&footerLock);
    return val;
}

void RemoveFooterWindow(HWND hwnd) {
    if(!footerLockInitialized)return;
    EnterCriticalSection(&footerLock);
    for(auto it=footerWindows.begin();it!=footerWindows.end();++it) {
        if(it->hwnd==hwnd){footerWindows.erase(it);break;}
    }
    LeaveCriticalSection(&footerLock);
}

void RemoveSubmenuWindow(HWND hwnd) {
    if(!footerLockInitialized)return;
    EnterCriticalSection(&footerLock);
    for(auto it=submenuWindows.begin();it!=submenuWindows.end();++it) {
        if(*it==hwnd){submenuWindows.erase(it);break;}
    }
    LeaveCriticalSection(&footerLock);
}

void PruneDeadMenuWindowsLocked() {
    for(auto it=footerWindows.begin();it!=footerWindows.end();) {
        if(!IsWindow(it->hwnd))it=footerWindows.erase(it);
        else ++it;
    }
    for(auto it=submenuWindows.begin();it!=submenuWindows.end();) {
        if(!IsWindow(*it))it=submenuWindows.erase(it);
        else ++it;
    }
}

void ClearRightIconSlots(HWND hwnd) {
    if(!footerLockInitialized)return;
    EnterCriticalSection(&footerLock);
    for(auto& item:footerWindows) {
        if(item.hwnd==hwnd) {
            item.rightIconSlots.clear();
            item.crispRepaintCount=0;
            break;
        }
    }
    LeaveCriticalSection(&footerLock);
}

bool RecordRightIconSlot(HWND hwnd,int centerY,const wchar_t* iconKey,UINT dpi) {
    if(!footerLockInitialized || !iconKey)return false;
    bool addedOrChanged=false;
    int tol=MulDiv(6,dpi,96);
    EnterCriticalSection(&footerLock);
    for(auto& item:footerWindows) {
        if(item.hwnd!=hwnd)continue;
        bool matched=false;
        for(auto& slot:item.rightIconSlots) {
            if(slot.iconKey==iconKey && abs(slot.centerY-centerY)<=tol) {
                slot.centerY=centerY;
                matched=true;
                break;
            }
        }
        if(!matched) {
            item.rightIconSlots.push_back({centerY,iconKey});
            addedOrChanged=true;
        }
        break;
    }
    LeaveCriticalSection(&footerLock);
    return addedOrChanged;
}

const wchar_t* LookupRightIconSlotKey(HWND hwnd,int centerY,UINT dpi) {
    if(!footerLockInitialized)return nullptr;
    int bestDist=MulDiv(10,dpi,96)+1;
    const wchar_t* bestKey=nullptr;
    EnterCriticalSection(&footerLock);
    for(const auto& item:footerWindows) {
        if(item.hwnd!=hwnd)continue;
        for(const auto& slot:item.rightIconSlots) {
            int d=abs(slot.centerY-centerY);
            if(d<bestDist) {
                bestDist=d;
                bestKey=slot.iconKey;
            }
        }
        break;
    }
    LeaveCriticalSection(&footerLock);
    return bestKey;
}

bool CanTriggerCrispRepaint(HWND hwnd) {
    if(!footerLockInitialized)return false;
    bool allow=false;
    EnterCriticalSection(&footerLock);
    for(auto& item:footerWindows) {
        if(item.hwnd==hwnd) {
            if(item.crispRepaintCount<2) {
                ++item.crispRepaintCount;
                allow=true;
            }
            break;
        }
    }
    LeaveCriticalSection(&footerLock);
    return allow;
}

HICON LoadPackAssetIconOnly(const wchar_t* fileName,int iconSize) {
    if(!fileName || !*fileName)return nullptr;
    wchar_t localAppData[MAX_PATH]{};
    DWORD n=GetEnvironmentVariableW(L"LOCALAPPDATA",localAppData,MAX_PATH);
    if(n>0 && n<MAX_PATH) {
        std::wstring assetPath=std::wstring(localAppData)+L"\\AeroForge\\Classic95\\Assets\\"+fileName;
        return reinterpret_cast<HICON>(LoadImageW(nullptr,assetPath.c_str(),IMAGE_ICON,iconSize,iconSize,LR_LOADFROMFILE));
    }
    return nullptr;
}

HICON GetCachedRightColumnIcon(const wchar_t* key,int iconSize) {
    if(!key || iconSize<=0 || !footerLockInitialized)return nullptr;
    EnterCriticalSection(&footerLock);
    for(const auto& entry:cachedRightIcons) {
        if(entry.key==key && entry.size==iconSize) {
            HICON found=entry.icon;
            LeaveCriticalSection(&footerLock);
            return found;
        }
    }
    LeaveCriticalSection(&footerLock);

    const wchar_t* fallback=nullptr;
    if(!wcscmp(key,L"recent-documents.ico"))fallback=L"documents.ico";
    else if(!wcscmp(key,L"defaults.ico"))fallback=L"settings.ico";
    HICON loaded=LoadPackAssetIconOnly(key,iconSize);
    if(!loaded && fallback)loaded=LoadPackAssetIconOnly(fallback,iconSize);

    EnterCriticalSection(&footerLock);
    bool exists=false;
    for(const auto& entry:cachedRightIcons) {
        if(entry.key==key && entry.size==iconSize){exists=true;break;}
    }
    if(!exists)cachedRightIcons.push_back({key,iconSize,loaded});
    else if(loaded)DestroyIcon(loaded);
    HICON result=nullptr;
    for(const auto& entry:cachedRightIcons) {
        if(entry.key==key && entry.size==iconSize){result=entry.icon;break;}
    }
    LeaveCriticalSection(&footerLock);
    return result;
}

HFONT GetCachedBoldFontForDc(HDC hdc) {
    if(!hdc || !footerLockInitialized)return nullptr;
    HFONT cur=static_cast<HFONT>(GetCurrentObject(hdc,OBJ_FONT));
    if(!cur)return nullptr;
    LOGFONTW lf{};
    if(!GetObjectW(cur,sizeof(lf),&lf))return nullptr;
    if(lf.lfWeight>=FW_BOLD)return nullptr;
    std::wstring face=lf.lfFaceName;

    EnterCriticalSection(&footerLock);
    for(const auto& c:cachedBoldFonts) {
        if(c.height==lf.lfHeight && c.face==face) {
            HFONT f=c.font;
            LeaveCriticalSection(&footerLock);
            return f;
        }
    }
    LeaveCriticalSection(&footerLock);

    lf.lfWeight=FW_BOLD;
    HFONT bold=CreateFontIndirectW(&lf);
    if(!bold)return nullptr;

    EnterCriticalSection(&footerLock);
    HFONT result=bold;
    bool exists=false;
    for(const auto& c:cachedBoldFonts) {
        if(c.height==lf.lfHeight && c.face==face){result=c.font;exists=true;break;}
    }
    if(!exists)cachedBoldFonts.push_back({lf.lfHeight,face,bold});
    else DeleteObject(bold);
    LeaveCriticalSection(&footerLock);
    return result;
}

std::wstring NormalizeMenuLabel(LPCWSTR text,int cch) {
    if(!text)return L"";
    std::wstring raw=(cch<0)?std::wstring(text):std::wstring(text,static_cast<size_t>(cch));
    std::wstring stripped;
    stripped.reserve(raw.size());
    for(wchar_t ch:raw) {
        if(ch==L'&' || ch==L'\u2026')continue;
        stripped.push_back(ch);
    }
    while(!stripped.empty() && (stripped.front()==L' ' || stripped.front()==L'\t' || stripped.front()==L'\r' || stripped.front()==L'\n'))
        stripped.erase(stripped.begin());
    while(!stripped.empty() && (stripped.back()==L' ' || stripped.back()==L'\t' || stripped.back()==L'\r' || stripped.back()==L'\n' || stripped.back()==L'.'))
        stripped.pop_back();
    if(stripped.empty())return L"";
    CharLowerBuffW(stripped.data(),static_cast<DWORD>(stripped.size()));
    return stripped;
}

struct XpRightItemSpec {
    bool matched=false;
    bool bold=false;
    const wchar_t* iconKey=nullptr;
};

XpRightItemSpec MatchXpRightColumnItem(const std::wstring& norm) {
    // 5 native Windows XP SP3 bold right-column system items (RU + EN)
    if(norm==L"\u043C\u043E\u0438 \u0434\u043E\u043A\u0443\u043C\u0435\u043D\u0442\u044B" || norm==L"my documents")
        return {true,true,L"documents.ico"};
    if(norm==L"\u043D\u0435\u0434\u0430\u0432\u043D\u0438\u0435 \u0434\u043E\u043A\u0443\u043C\u0435\u043D\u0442\u044B" || norm==L"my recent documents")
        return {true,true,L"recent-documents.ico"};
    if(norm==L"\u043C\u043E\u0438 \u0440\u0438\u0441\u0443\u043D\u043A\u0438" || norm==L"my pictures")
        return {true,true,L"pictures.ico"};
    if(norm==L"\u043C\u043E\u044F \u043C\u0443\u0437\u044B\u043A\u0430" || norm==L"my music")
        return {true,true,L"music.ico"};
    if(norm==L"\u043C\u043E\u0439 \u043A\u043E\u043C\u043F\u044C\u044E\u0442\u0435\u0440" || norm==L"my computer")
        return {true,true,L"computer.ico"};

    // Remaining 6 regular right-column items (crisp 24x24 icons, regular weight)
    if(norm==L"\u043F\u0430\u043D\u0435\u043B\u044C \u0443\u043F\u0440\u0430\u0432\u043B\u0435\u043D\u0438\u044F" || norm==L"control panel")
        return {true,false,L"settings.ico"};
    if(norm==L"\u0432\u044B\u0431\u043E\u0440 \u043F\u0440\u043E\u0433\u0440\u0430\u043C\u043C \u043F\u043E \u0443\u043C\u043E\u043B\u0447\u0430\u043D\u0438\u044E" || norm==L"set program access and defaults")
        return {true,false,L"defaults.ico"};
    if(norm==L"\u043F\u0440\u0438\u043D\u0442\u0435\u0440\u044B \u0438 \u0444\u0430\u043A\u0441\u044B" || norm==L"printers and faxes")
        return {true,false,L"printers.ico"};
    if(norm==L"\u0441\u043F\u0440\u0430\u0432\u043A\u0430 \u0438 \u043F\u043E\u0434\u0434\u0435\u0440\u0436\u043A\u0430" || norm==L"help and support")
        return {true,false,L"help.ico"};
    if(norm==L"\u043F\u043E\u0438\u0441\u043A" || norm==L"search")
        return {true,false,L"search.ico"};
    if(norm.rfind(L"\u0432\u044B\u043F\u043E\u043B\u043D\u0438\u0442\u044C",0)==0 || norm.rfind(L"run",0)==0)
        return {true,false,L"run.ico"};

    return {};
}

bool IsAllProgramsLabel(const std::wstring& norm) {
    return norm==L"\u0432\u0441\u0435 \u043F\u0440\u043E\u0433\u0440\u0430\u043C\u043C\u044B" || norm==L"all programs";
}

struct XpFooterLayout {
    bool valid=false;
    UINT dpi=96;
    int footerH=42;
    int iconSz=24;
    RECT footerRect{};
    RECT logoffRect{};
    RECT shutdownRect{};
    RECT logoffIconRect{};
    RECT logoffTextRect{};
    RECT shutdownIconRect{};
    RECT shutdownTextRect{};
    const wchar_t* logoffText=nullptr;
    const wchar_t* shutdownText=nullptr;
};

XpFooterLayout ComputeXpFooterLayout(HWND hwnd) {
    XpFooterLayout out{};
    RECT client{};
    if(!GetClientRect(hwnd,&client))return out;
    int w=client.right-client.left;
    int h=client.bottom-client.top;
    if(w<260 || h<200)return out;

    out.dpi=WindowDpi(hwnd);
    out.footerH=MulDiv(41,out.dpi,96);
    out.iconSz=MulDiv(24,out.dpi,96);
    out.footerRect={0,h-out.footerH,w,h};

    bool ru=UseRussianLabels();
    out.logoffText=ru?L"\u0412\u044B\u0445\u043E\u0434 \u0438\u0437 \u0441\u0438\u0441\u0442\u0435\u043C\u044B":L"Log Off";
    out.shutdownText=ru?L"\u0412\u044B\u043A\u043B\u044E\u0447\u0435\u043D\u0438\u0435":L"Turn Off Computer";

    HDC hdc=GetDC(hwnd);
    SIZE szLogoff{55,14},szShutdown{85,14};
    if(hdc) {
        HFONT font=CreateFontW(-MulDiv(8,out.dpi,72),0,0,0,FW_NORMAL,FALSE,FALSE,FALSE,
            DEFAULT_CHARSET,OUT_DEFAULT_PRECIS,CLIP_DEFAULT_PRECIS,CLEARTYPE_QUALITY,DEFAULT_PITCH|FF_SWISS,L"Tahoma");
        HGDIOBJ oldFont=font?SelectObject(hdc,font):nullptr;
        GetTextExtentPoint32W(hdc,out.logoffText,static_cast<int>(wcslen(out.logoffText)),&szLogoff);
        GetTextExtentPoint32W(hdc,out.shutdownText,static_cast<int>(wcslen(out.shutdownText)),&szShutdown);
        if(oldFont)SelectObject(hdc,oldFont);
        if(font)DeleteObject(font);
        ReleaseDC(hwnd,hdc);
    }

    int padX=MulDiv(3,out.dpi,96);
    int iconGap=MulDiv(4,out.dpi,96);
    int btnGap=MulDiv(ru?8:12,out.dpi,96);
    int rightMargin=MulDiv(11,out.dpi,96);
    int btnH=MulDiv(28,out.dpi,96);
    int btnTop=(h-out.footerH)+(out.footerH-btnH)/2;

    int shutdownW=padX+out.iconSz+iconGap+szShutdown.cx+padX;
    int logoffW=padX+out.iconSz+iconGap+szLogoff.cx+padX;

    out.shutdownRect={w-rightMargin-shutdownW,btnTop,w-rightMargin,btnTop+btnH};
    out.logoffRect={out.shutdownRect.left-btnGap-logoffW,btnTop,out.shutdownRect.left-btnGap,btnTop+btnH};

    int iconTop=btnTop+(btnH-out.iconSz)/2;
    out.logoffIconRect={out.logoffRect.left+padX,iconTop,out.logoffRect.left+padX+out.iconSz,iconTop+out.iconSz};
    out.logoffTextRect={out.logoffIconRect.right+iconGap,btnTop,out.logoffRect.right-padX,btnTop+btnH};

    out.shutdownIconRect={out.shutdownRect.left+padX,iconTop,out.shutdownRect.left+padX+out.iconSz,iconTop+out.iconSz};
    out.shutdownTextRect={out.shutdownIconRect.right+iconGap,btnTop,out.shutdownRect.right-padX,btnTop+btnH};

    out.valid=out.logoffRect.left>=MulDiv(6,out.dpi,96);
    return out;
}

enum class XpLunaScheme {
    Blue,
    Olive,
    Silver
};

XpLunaScheme DetectXpLunaScheme(HWND hwnd, HDC hdc, const XpFooterLayout& lay) {
    wchar_t variation[128]{};
    DWORD bytes=sizeof(variation);
    DWORD type=0;
    LSTATUS st=RegGetValueW(
        HKEY_CURRENT_USER,
        L"Software\\OpenShell\\StartMenu\\Settings",
        L"SkinVariationC2",
        RRF_RT_REG_SZ,
        &type,
        variation,
        &bytes);
    if(st==ERROR_SUCCESS) {
        std::wstring v=variation;
        for(auto& c:v)c=std::towlower(c);
        if(v.find(L"olive")!=std::wstring::npos)return XpLunaScheme::Olive;
        if(v.find(L"silver")!=std::wstring::npos)return XpLunaScheme::Silver;
        return XpLunaScheme::Blue;
    }
    int sampleX=lay.footerRect.left+MulDiv(8,lay.dpi,96);
    int sampleY=lay.footerRect.top+lay.footerH/2;
    COLORREF sample=GetPixel(hdc,sampleX,sampleY);
    if(sample!=CLR_INVALID) {
        int r=GetRValue(sample),g=GetGValue(sample),b=GetBValue(sample);
        int lum=(299*r+587*g+114*b)/1000;
        if(abs(r-b)<24 && lum>170)return XpLunaScheme::Silver;
        if(g>r+8 && g>b+8)return XpLunaScheme::Olive;
    }
    (void)hwnd;
    return XpLunaScheme::Blue;
}

void FillVerticalGradientBand(HDC hdc,int x,int y0,int y1,int width,COLORREF topColor,COLORREF bottomColor) {
    if(width<=0 || y1<=y0)return;
    TRIVERTEX verts[2]{};
    verts[0].x=x;
    verts[0].y=y0;
    verts[0].Red=static_cast<COLOR16>(GetRValue(topColor)<<8);
    verts[0].Green=static_cast<COLOR16>(GetGValue(topColor)<<8);
    verts[0].Blue=static_cast<COLOR16>(GetBValue(topColor)<<8);
    verts[0].Alpha=0;
    verts[1].x=x+width;
    verts[1].y=y1;
    verts[1].Red=static_cast<COLOR16>(GetRValue(bottomColor)<<8);
    verts[1].Green=static_cast<COLOR16>(GetGValue(bottomColor)<<8);
    verts[1].Blue=static_cast<COLOR16>(GetBValue(bottomColor)<<8);
    verts[1].Alpha=0;
    GRADIENT_RECT rect{0,1};
    GradientFill(hdc,verts,2,&rect,1,GRADIENT_FILL_RECT_V);
}

void PaintXpFooterOverlay(HWND hwnd,HDC hdc) {
    if(!hdc)return;
    XpFooterLayout lay=ComputeXpFooterLayout(hwnd);
    if(!lay.valid)return;

    int innerX=lay.footerRect.left+1;
    int innerY=lay.footerRect.top;
    int innerW=(lay.footerRect.right-lay.footerRect.left)-2;
    int innerH=lay.footerRect.bottom-lay.footerRect.top;
    if(innerW<=0 || innerH<=0)return;

    XpLunaScheme scheme=DetectXpLunaScheme(hwnd,hdc,lay);
    bool darkText=(scheme==XpLunaScheme::Silver);
    COLORREF seamColor=RGB(0x18,0x65,0xCD);
    COLORREF band1Top=RGB(0x43,0x8B,0xE3),band1Bot=RGB(0x30,0x7F,0xE3);
    COLORREF band2Bot=RGB(0x0F,0x60,0xCC),band3Bot=RGB(0x0C,0x56,0xC0);
    COLORREF hotPenColor=RGB(0xD2,0xE8,0xFF);
    COLORREF shadowColor=RGB(0x0A,0x24,0x6A);
    bool threeBand=true;
    if(scheme==XpLunaScheme::Olive) {
        seamColor=RGB(0x7F,0x98,0x46);
        band1Top=RGB(0xA9,0xBF,0x72);
        band1Bot=RGB(0x96,0xAD,0x5E);
        band2Bot=RGB(0x76,0x8D,0x41);
        hotPenColor=RGB(0xE4,0xF0,0xC8);
        shadowColor=RGB(0x3D,0x4E,0x1A);
        threeBand=false;
    } else if(scheme==XpLunaScheme::Silver) {
        seamColor=RGB(0x98,0x97,0xB0);
        band1Top=RGB(0xE0,0xE0,0xEC);
        band1Bot=RGB(0xC8,0xC7,0xD9);
        band2Bot=RGB(0x9E,0x9D,0xB4);
        hotPenColor=RGB(0x69,0x70,0x84);
        threeBand=false;
    }

    HDC drawDc=hdc;
    HDC memDc=CreateCompatibleDC(hdc);
    HBITMAP memBmp=memDc?CreateCompatibleBitmap(hdc,innerW,innerH):nullptr;
    HGDIOBJ oldBmp=nullptr;
    int ox=0,oy=0;
    if(memDc && memBmp) {
        oldBmp=SelectObject(memDc,memBmp);
        drawDc=memDc;
        ox=-innerX;
        oy=-innerY;
    } else {
        if(memBmp)DeleteObject(memBmp);
        if(memDc)DeleteDC(memDc);
        memDc=nullptr;
        memBmp=nullptr;
    }

    int baseX=(drawDc==memDc)?0:innerX;
    int baseY=(drawDc==memDc)?0:innerY;
    int saved=SaveDC(drawDc);

    if(scheme==XpLunaScheme::Blue) {
        // Exact 41-row Windows XP SP3 Luna Blue Start footer LUT (01-start-1024.png x=50, y=697..737).
        static constexpr COLORREF kXpFooterBlueLut[41]={
            RGB(0x18,0x65,0xCD),RGB(0x43,0x8B,0xE3),RGB(0x43,0x8B,0xE3),RGB(0x42,0x8A,0xE3),
            RGB(0x40,0x8A,0xE3),RGB(0x43,0x8B,0xE4),RGB(0x41,0x8A,0xE5),RGB(0x40,0x8A,0xE3),
            RGB(0x3E,0x89,0xE3),RGB(0x3C,0x87,0xE3),RGB(0x3A,0x86,0xE3),RGB(0x38,0x85,0xE4),
            RGB(0x37,0x83,0xE2),RGB(0x36,0x82,0xE3),RGB(0x34,0x81,0xE3),RGB(0x32,0x80,0xE3),
            RGB(0x30,0x7F,0xE3),RGB(0x2D,0x7D,0xE2),RGB(0x2A,0x7B,0xE2),RGB(0x29,0x79,0xE1),
            RGB(0x25,0x77,0xDF),RGB(0x23,0x75,0xE0),RGB(0x22,0x74,0xDE),RGB(0x20,0x73,0xDE),
            RGB(0x1F,0x72,0xDE),RGB(0x1D,0x70,0xDC),RGB(0x1B,0x6F,0xDC),RGB(0x19,0x6D,0xDB),
            RGB(0x18,0x6D,0xDB),RGB(0x17,0x6C,0xDA),RGB(0x17,0x6B,0xD8),RGB(0x16,0x6A,0xD7),
            RGB(0x15,0x68,0xD6),RGB(0x13,0x67,0xD5),RGB(0x12,0x66,0xD3),RGB(0x11,0x64,0xD1),
            RGB(0x11,0x64,0xD1),RGB(0x10,0x62,0xCF),RGB(0x0F,0x60,0xCC),RGB(0x0D,0x5B,0xC7),
            RGB(0x0C,0x56,0xC0)
        };
        HBRUSH dcBrush=static_cast<HBRUSH>(GetStockObject(DC_BRUSH));
        for(int r=0;r<innerH;++r) {
            int idx=(innerH>1)?(r*40/(innerH-1)):0;
            if(idx<0)idx=0;
            if(idx>40)idx=40;
            SetDCBrushColor(drawDc,kXpFooterBlueLut[idx]);
            RECT rowRc{baseX,baseY+r,baseX+innerW,baseY+r+1};
            FillRect(drawDc,&rowRc,dcBrush);
        }
    } else {
        RECT seamRc{baseX,baseY,baseX+innerW,baseY+1};
        HBRUSH seamBrush=CreateSolidBrush(seamColor);
        if(seamBrush) {
            FillRect(drawDc,&seamRc,seamBrush);
            DeleteObject(seamBrush);
        }
        int yMid1=baseY+MulDiv(16,lay.dpi,96);
        if(yMid1>baseY+innerH)yMid1=baseY+innerH;
        FillVerticalGradientBand(drawDc,baseX,baseY+1,yMid1,innerW,band1Top,band1Bot);
        if(threeBand) {
            int yMid2=baseY+MulDiv(38,lay.dpi,96);
            if(yMid2<yMid1)yMid2=yMid1;
            if(yMid2>baseY+innerH)yMid2=baseY+innerH;
            FillVerticalGradientBand(drawDc,baseX,yMid1,yMid2,innerW,band1Bot,band2Bot);
            FillVerticalGradientBand(drawDc,baseX,yMid2,baseY+innerH,innerW,band2Bot,band3Bot);
        } else {
            FillVerticalGradientBand(drawDc,baseX,yMid1,baseY+innerH,innerW,band1Bot,band2Bot);
        }
    }

    EnsureFooterIcons(lay.iconSz);
    int hot=GetFooterHotButton(hwnd);

    HFONT normalFont=CreateFontW(-MulDiv(8,lay.dpi,72),0,0,0,FW_NORMAL,FALSE,FALSE,FALSE,
        DEFAULT_CHARSET,OUT_DEFAULT_PRECIS,CLIP_DEFAULT_PRECIS,CLEARTYPE_QUALITY,DEFAULT_PITCH|FF_SWISS,L"Tahoma");
    HFONT hotFont=CreateFontW(-MulDiv(8,lay.dpi,72),0,0,0,FW_NORMAL,FALSE,TRUE,FALSE,
        DEFAULT_CHARSET,OUT_DEFAULT_PRECIS,CLIP_DEFAULT_PRECIS,CLEARTYPE_QUALITY,DEFAULT_PITCH|FF_SWISS,L"Tahoma");
    SetBkMode(drawDc,TRANSPARENT);

    struct BtnDraw { int id; RECT box; RECT iconRc; RECT textRc; HICON icon; const wchar_t* text; };
    BtnDraw buttons[2]={
        {1,lay.logoffRect,lay.logoffIconRect,lay.logoffTextRect,cachedLogoffIcon,lay.logoffText},
        {2,lay.shutdownRect,lay.shutdownIconRect,lay.shutdownTextRect,cachedShutdownIcon,lay.shutdownText},
    };
    for(auto& b:buttons) {
        OffsetRect(&b.box,ox,oy);
        OffsetRect(&b.iconRc,ox,oy);
        OffsetRect(&b.textRc,ox,oy);
        bool isHot=(hot==b.id);
        if(isHot) {
            HPEN pen=CreatePen(PS_SOLID,1,hotPenColor);
            HGDIOBJ oldPen=SelectObject(drawDc,pen);
            HGDIOBJ oldBrush=SelectObject(drawDc,GetStockObject(NULL_BRUSH));
            RoundRect(drawDc,b.box.left,b.box.top,b.box.right,b.box.bottom,4,4);
            SelectObject(drawDc,oldBrush);
            SelectObject(drawDc,oldPen);
            DeleteObject(pen);
        }
        if(b.icon) {
            DrawIconEx(drawDc,b.iconRc.left,b.iconRc.top,b.icon,lay.iconSz,lay.iconSz,0,nullptr,DI_NORMAL);
        }
        HFONT useFont=(isHot && hotFont)?hotFont:normalFont;
        if(useFont)SelectObject(drawDc,useFont);
        if(!darkText) {
            RECT shadowRc=b.textRc;
            OffsetRect(&shadowRc,1,1);
            SetTextColor(drawDc,shadowColor);
            DrawTextW(drawDc,b.text,-1,&shadowRc,DT_SINGLELINE|DT_VCENTER|DT_LEFT|DT_NOPREFIX);
            SetTextColor(drawDc,RGB(255,255,255));
        } else {
            SetTextColor(drawDc,RGB(0,0,0));
        }
        DrawTextW(drawDc,b.text,-1,&b.textRc,DT_SINGLELINE|DT_VCENTER|DT_LEFT|DT_NOPREFIX);
    }

    RestoreDC(drawDc,saved);
    if(normalFont)DeleteObject(normalFont);
    if(hotFont)DeleteObject(hotFont);

    if(memDc && memBmp) {
        BitBlt(hdc,innerX,innerY,innerW,innerH,memDc,0,0,SRCCOPY);
        SelectObject(memDc,oldBmp);
        DeleteObject(memBmp);
        DeleteDC(memDc);
    }
}

void TriggerFooterAction(int buttonId) {
    const wchar_t* arg=(buttonId==1)?L"--xp-logoff":L"--xp-shutdown";
    if(!controller.empty() && GetFileAttributesW(controller.c_str())!=INVALID_FILE_ATTRIBUTES) {
        std::wstring cmd=L"\""+controller+L"\" "+arg;
        STARTUPINFOW si{sizeof(si)};
        PROCESS_INFORMATION pi{};
        if(CreateProcessW(controller.c_str(),cmd.data(),nullptr,nullptr,FALSE,0,nullptr,nullptr,&si,&pi)) {
            CloseHandle(pi.hThread);
            CloseHandle(pi.hProcess);
            return;
        }
    }
    if(buttonId==1) {
        ExitWindowsEx(EWX_LOGOFF,0);
    } else if(original) {
        original(nullptr,L"open",L"shutdown.exe",L"/s /t 0",nullptr,SW_HIDE);
    }
}

int HitTestFooterButton(HWND hwnd,POINT pt) {
    XpFooterLayout lay=ComputeXpFooterLayout(hwnd);
    if(!lay.valid)return 0;
    if(PtInRect(&lay.logoffRect,pt))return 1;
    if(PtInRect(&lay.shutdownRect,pt))return 2;
    return 0;
}

static bool IsXpHoverBlue(COLORREF c) {
    if(c==CLR_INVALID)return false;
    return abs(static_cast<int>(GetRValue(c))-0x31)<=10
        && abs(static_cast<int>(GetGValue(c))-0x6A)<=10
        && abs(static_cast<int>(GetBValue(c))-0xC5)<=10;
}

static bool IsNearColor(COLORREF c,int rr,int gg,int bb,int tol) {
    if(c==CLR_INVALID)return false;
    return abs(static_cast<int>(GetRValue(c))-rr)<=tol
        && abs(static_cast<int>(GetGValue(c))-gg)<=tol
        && abs(static_cast<int>(GetBValue(c))-bb)<=tol;
}

void PaintXpSeparatorAlignFix(HWND hwnd,HDC hdc) {
    if(!hdc || !hwnd)return;
    RECT client{};
    if(!GetClientRect(hwnd,&client))return;
    int cw=client.right-client.left;
    int ch=client.bottom-client.top;
    if(cw<260 || ch<200)return;
    UINT dpi=WindowDpi(hwnd);
    int dividerX=cw/2-MulDiv(6,dpi,96);
    int footerTop=ch-MulDiv(41,dpi,96);
    int leftOuter=MulDiv(4,dpi,96);

    // 1. Orange header transition: client y=64..65 -> y=65..66 (screen 324..325 -> 325..326).
    int orangeCheckX=MulDiv(100,dpi,96);
    int oy0=MulDiv(64,dpi,96);
    COLORREF cOy0=GetPixel(hdc,orangeCheckX,oy0);
    COLORREF cOy2=GetPixel(hdc,orangeCheckX,oy0+2);
    if(cOy0!=CLR_INVALID && cOy2!=CLR_INVALID
        && GetRValue(cOy0)>170 && GetBValue(cOy0)<120
        && GetRValue(cOy2)>240 && GetGValue(cOy2)>240 && GetBValue(cOy2)>240) {
        int stripW=cw-leftOuter-MulDiv(6,dpi,96);
        if(stripW>8 && oy0>=1) {
            BitBlt(hdc,leftOuter,oy0+1,stripW,2,hdc,leftOuter,oy0,SRCCOPY);
            BitBlt(hdc,leftOuter,oy0,stripW,1,hdc,leftOuter,oy0-1,SRCCOPY);
        }
    }

    // 2. Right-column blue separators (#81B6FF): screen 484/582 -> 486/584 (+2px, idempotent).
    int rSampleX=MulDiv(270,dpi,96);
    int rLeft=dividerX+MulDiv(4,dpi,96);
    int rRight=cw-MulDiv(8,dpi,96);
    if(rRight>rLeft) {
        HBRUSH rBg=CreateSolidBrush(RGB(0xD3,0xE5,0xFA));
        if(rBg) {
            const int rTargets[]={224,322};
            for(int rawY:rTargets) {
                int baseY=MulDiv(rawY,dpi,96);
                int foundY=-1;
                for(int y=baseY-MulDiv(2,dpi,96);y<=baseY;++y) {
                    if(IsNearColor(GetPixel(hdc,rSampleX,y),0x81,0xB6,0xFF,14)) {
                        foundY=y;
                        break;
                    }
                }
                int shift=MulDiv(2,dpi,96);
                if(foundY>=0 && foundY+shift<footerTop
                    && IsNearColor(GetPixel(hdc,rSampleX,foundY+shift),0xD3,0xE5,0xFA,16)) {
                    BitBlt(hdc,rLeft,foundY+shift,rRight-rLeft,1,hdc,rLeft,foundY,SRCCOPY);
                    RECT clearRc{rLeft,foundY,rRight,foundY+1};
                    FillRect(hdc,&clearRc,rBg);
                }
            }
            DeleteObject(rBg);
        }
    }

    // 3. Left-column gray separators (#D3D3C8): screen 412 -> 416 (+4px) and 652 -> 661 (footerTop - 36).
    int lSampleX=MulDiv(100,dpi,96);
    int lLeft=MulDiv(8,dpi,96);
    int lRight=dividerX-MulDiv(8,dpi,96);
    if(lRight>lLeft) {
        HBRUSH white=CreateSolidBrush(RGB(0xFF,0xFF,0xFF));
        if(white) {
            // Upper left separator.
            int uMin=MulDiv(148,dpi,96);
            int uMax=MulDiv(156,dpi,96);
            int uFound=-1;
            for(int y=uMin;y<=uMax;++y) {
                if(IsNearColor(GetPixel(hdc,lSampleX,y),0xD3,0xD3,0xC8,14)) {
                    uFound=y;
                    break;
                }
            }
            int uTarget=uFound+MulDiv(4,dpi,96);
            if(uFound>=0 && uTarget<footerTop-MulDiv(40,dpi,96)
                && IsNearColor(GetPixel(hdc,lSampleX,uTarget),0xFF,0xFF,0xFF,10)) {
                BitBlt(hdc,lLeft,uTarget,lRight-lLeft,1,hdc,lLeft,uFound,SRCCOPY);
                RECT clearRc{lLeft,uFound,lRight,uFound+1};
                FillRect(hdc,&clearRc,white);
            }

            // Lower left separator (above All Programs hover band).
            int dMin=MulDiv(388,dpi,96);
            int dMax=MulDiv(398,dpi,96);
            int dTarget=footerTop-MulDiv(36,dpi,96);
            int hoverTop=footerTop-MulDiv(29,dpi,96);
            int dFound=-1;
            for(int y=dMin;y<=dMax && y<dTarget;++y) {
                if(IsNearColor(GetPixel(hdc,lSampleX,y),0xD3,0xD3,0xC8,14)) {
                    dFound=y;
                    break;
                }
            }
            if(dFound>=0 && dTarget<hoverTop
                && IsNearColor(GetPixel(hdc,lSampleX,dTarget),0xFF,0xFF,0xFF,10)) {
                BitBlt(hdc,lLeft,dTarget,lRight-lLeft,1,hdc,lLeft,dFound,SRCCOPY);
                RECT clearRc{lLeft,dFound,lRight,dFound+1};
                FillRect(hdc,&clearRc,white);
            }
            DeleteObject(white);
        }
    }
}

void PaintXpAllProgramsBandFix(HWND hwnd,HDC hdc) {
    if(!hdc || !hwnd)return;
    RECT client{};
    if(!GetClientRect(hwnd,&client))return;
    int cw=client.right-client.left;
    int ch=client.bottom-client.top;
    if(cw<260 || ch<200)return;
    UINT dpi=WindowDpi(hwnd);
    int dividerX=cw/2-MulDiv(6,dpi,96);
    int footerTop=ch-MulDiv(41,dpi,96);
    int sampleX=MulDiv(12,dpi,96);
    int backupX=MulDiv(80,dpi,96);
    int sampleY=footerTop-MulDiv(19,dpi,96);
    if(!IsXpHoverBlue(GetPixel(hdc,sampleX,sampleY)))return;

    // Trim All Programs hover band dynamically to authentic XP 24px (x=8..181, y=668..691).
    // Scanning stops immediately on any non-hover-blue row so neutral gray separator above is preserved.
    HBRUSH white=CreateSolidBrush(RGB(0xFF,0xFF,0xFF));
    if(!white)return;
    int leftOuter=MulDiv(4,dpi,96);
    int leftInner=MulDiv(8,dpi,96);
    int rightInner=MulDiv(182,dpi,96);
    int rightOuter=dividerX-MulDiv(2,dpi,96);
    int bandTopInner=footerTop-MulDiv(29,dpi,96);
    int bandBotInner=footerTop-MulDiv(5,dpi,96);
    int minScanY=footerTop-MulDiv(48,dpi,96);
    if(minScanY<0)minScanY=0;
    int detectedTop=bandTopInner;
    for(int y=bandTopInner-1;y>=minScanY;--y) {
        if(IsXpHoverBlue(GetPixel(hdc,sampleX,y)) || IsXpHoverBlue(GetPixel(hdc,backupX,y))) {
            detectedTop=y;
        } else {
            break;
        }
    }
    if(detectedTop<bandTopInner) {
        RECT topRc{leftOuter,detectedTop,rightOuter,bandTopInner};
        FillRect(hdc,&topRc,white);
    }
    RECT botRc{leftOuter,bandBotInner,rightOuter,footerTop};
    RECT lRc{leftOuter,bandTopInner,leftInner,bandBotInner};
    RECT rRc{rightInner,bandTopInner,rightOuter,bandBotInner};
    FillRect(hdc,&botRc,white);
    FillRect(hdc,&lRc,white);
    if(rightOuter>rightInner)FillRect(hdc,&rRc,white);
    DeleteObject(white);
}

LRESULT CALLBACK XpStartFooterSubclassProc(HWND hwnd,UINT uMsg,WPARAM wParam,LPARAM lParam,UINT_PTR uIdSubclass,DWORD_PTR) {
    switch(uMsg) {
        case WM_PAINT:
        case WM_PRINTCLIENT: {
            XpRootPaintContext prevCtx=g_xpPaintCtx;
            RECT client{};
            bool scoped=(!g_unloading.load(std::memory_order_acquire) && GetClientRect(hwnd,&client) && (client.right-client.left)>=260 && (client.bottom-client.top)>=200);
            if(scoped) {
                UINT dpi=WindowDpi(hwnd);
                int cw=client.right-client.left;
                int ch=client.bottom-client.top;
                g_xpPaintCtx={true,hwnd,dpi,cw,ch,cw/2-MulDiv(6,dpi,96),MulDiv(65,dpi,96),ch-MulDiv(41,dpi,96),false,GetAllProgramsTextRight(hwnd)};
            }
            LRESULT res=DefSubclassProc(hwnd,uMsg,wParam,lParam);
            bool needRepaint=scoped && g_xpPaintCtx.needsCrispRepaint;
            g_xpPaintCtx=prevCtx;
            if(!g_unloading.load(std::memory_order_acquire)) {
                if(uMsg==WM_PAINT) {
                    HDC hdc=GetDC(hwnd);
                    if(hdc) {
                        PaintXpSeparatorAlignFix(hwnd,hdc);
                        PaintXpAllProgramsBandFix(hwnd,hdc);
                        PaintXpFooterOverlay(hwnd,hdc);
                        ReleaseDC(hwnd,hdc);
                    }
                    if(needRepaint && CanTriggerCrispRepaint(hwnd)) {
                        InvalidateRect(hwnd,nullptr,FALSE);
                    }
                } else {
                    PaintXpSeparatorAlignFix(hwnd,reinterpret_cast<HDC>(wParam));
                    PaintXpAllProgramsBandFix(hwnd,reinterpret_cast<HDC>(wParam));
                    PaintXpFooterOverlay(hwnd,reinterpret_cast<HDC>(wParam));
                }
            }
            return res;
        }
        case WM_SIZE: {
            ClearRightIconSlots(hwnd);
            break;
        }
        case WM_MOUSEMOVE: {
            POINT pt{static_cast<short>(LOWORD(lParam)),static_cast<short>(HIWORD(lParam))};
            int hit=HitTestFooterButton(hwnd,pt);
            int prev=GetFooterHotButton(hwnd);
            if(hit!=prev) {
                SetFooterHotButton(hwnd,hit);
                if(hit!=0) {
                    TRACKMOUSEEVENT tme{sizeof(tme),TME_LEAVE,hwnd,0};
                    TrackMouseEvent(&tme);
                }
                XpFooterLayout lay=ComputeXpFooterLayout(hwnd);
                if(lay.valid)InvalidateRect(hwnd,&lay.footerRect,FALSE);
            }
            if(hit!=0)return 0;
            break;
        }
        case WM_MOUSELEAVE: {
            if(GetFooterHotButton(hwnd)!=0) {
                SetFooterHotButton(hwnd,0);
                XpFooterLayout lay=ComputeXpFooterLayout(hwnd);
                if(lay.valid)InvalidateRect(hwnd,&lay.footerRect,FALSE);
            }
            break;
        }
        case WM_SETCURSOR: {
            if(LOWORD(lParam)==HTCLIENT) {
                POINT pt{};
                GetCursorPos(&pt);
                ScreenToClient(hwnd,&pt);
                if(HitTestFooterButton(hwnd,pt)!=0) {
                    SetCursor(LoadCursorW(nullptr,IDC_HAND));
                    return TRUE;
                }
            }
            break;
        }
        case WM_LBUTTONDOWN: {
            POINT pt{static_cast<short>(LOWORD(lParam)),static_cast<short>(HIWORD(lParam))};
            if(HitTestFooterButton(hwnd,pt)!=0)return 0;
            break;
        }
        case WM_LBUTTONUP: {
            POINT pt{static_cast<short>(LOWORD(lParam)),static_cast<short>(HIWORD(lParam))};
            int hit=HitTestFooterButton(hwnd,pt);
            if(hit!=0) {
                PostMessageW(hwnd,WM_CANCELMODE,0,0);
                TriggerFooterAction(hit);
                return 0;
            }
            break;
        }
        case WM_NCDESTROY: {
            RemoveWindowSubclass(hwnd,XpStartFooterSubclassProc,uIdSubclass);
            RemoveFooterWindow(hwnd);
            break;
        }
    }
    return DefSubclassProc(hwnd,uMsg,wParam,lParam);
}

LRESULT CALLBACK XpSubmenuAnchorSubclassProc(HWND hwnd,UINT uMsg,WPARAM wParam,LPARAM lParam,UINT_PTR uIdSubclass,DWORD_PTR) {
    if(uMsg==WM_WINDOWPOSCHANGING && !g_unloading.load(std::memory_order_acquire) && lParam) {
        auto* wp=reinterpret_cast<WINDOWPOS*>(lParam);
        if(!(wp->flags & SWP_NOMOVE)) {
            HWND rootHwnd=nullptr;
            if(footerLockInitialized) {
                EnterCriticalSection(&footerLock);
                PruneDeadMenuWindowsLocked();
                if(!footerWindows.empty())rootHwnd=footerWindows.front().hwnd;
                LeaveCriticalSection(&footerLock);
            }
            RECT rootRc{},curRc{};
            if(rootHwnd && IsWindow(rootHwnd) && GetWindowRect(rootHwnd,&rootRc) && GetWindowRect(hwnd,&curRc)) {
                UINT dpi=WindowDpi(rootHwnd);
                int minX=rootRc.left+MulDiv(160,dpi,96);
                int maxX=rootRc.left+MulDiv(240,dpi,96);
                int subH=!(wp->flags & SWP_NOSIZE)?wp->cy:(curRc.bottom-curRc.top);
                // Shift ONLY the root All Programs submenu (anchored near left-column divider & bottom), never Recent Documents or nested folders.
                if(wp->x>=minX && wp->x<=maxX && (wp->y+subH)>=rootRc.bottom-MulDiv(95,dpi,96)) {
                    wp->x=rootRc.left+MulDiv(145,dpi,96);
                    int maxBottom=rootRc.bottom-MulDiv(47,dpi,96); // 738 - 47 = 691 exact XP cascade lower edge.
                    if(subH>0 && (wp->y+subH)>maxBottom) {
                        wp->y=maxBottom-subH;
                        if(wp->y<rootRc.top)wp->y=rootRc.top;
                    }
                }
            }
        }
    } else if(uMsg==WM_NCDESTROY) {
        RemoveWindowSubclass(hwnd,XpSubmenuAnchorSubclassProc,uIdSubclass);
        RemoveSubmenuWindow(hwnd);
    }
    return DefSubclassProc(hwnd,uMsg,wParam,lParam);
}

bool IsMenuContainerClass(HWND hwnd) {
    if(!hwnd)return false;
    wchar_t cls[64]{};
    int len=GetClassNameW(hwnd,cls,64);
    return len>0 && !_wcsicmp(cls,L"OpenShell.CMenuContainer");
}

HRESULT WINAPI DrawThemeTextExHook(HTHEME hTheme,HDC hdc,int iPartId,int iStateId,LPCWSTR pszText,int cchText,DWORD dwTextFlags,LPRECT pRect,const DTTOPTS* pOptions) {
    if(g_unloading.load(std::memory_order_acquire) || tl_inXpHook || !g_xpPaintCtx.active || !pRect || !pszText || (dwTextFlags & DT_CALCRECT))
        return originalDrawThemeTextEx(hTheme,hdc,iPartId,iStateId,pszText,cchText,dwTextFlags,pRect,pOptions);

    bool rightCol=(pRect->left>=g_xpPaintCtx.dividerX && pRect->top>=g_xpPaintCtx.headerBottom && pRect->bottom<=g_xpPaintCtx.footerTop);
    bool leftBottom=(pRect->left<g_xpPaintCtx.dividerX && pRect->top>=g_xpPaintCtx.footerTop-MulDiv(50,g_xpPaintCtx.dpi,96) && pRect->bottom<=g_xpPaintCtx.footerTop);
    if(!rightCol && !leftBottom)
        return originalDrawThemeTextEx(hTheme,hdc,iPartId,iStateId,pszText,cchText,dwTextFlags,pRect,pOptions);

    std::wstring norm=NormalizeMenuLabel(pszText,cchText);
    bool wantBold=false;
    if(rightCol) {
        XpRightItemSpec spec=MatchXpRightColumnItem(norm);
        if(spec.matched) {
            int cy=(pRect->top+pRect->bottom)/2;
            if(RecordRightIconSlot(g_xpPaintCtx.hwnd,cy,spec.iconKey,g_xpPaintCtx.dpi))
                g_xpPaintCtx.needsCrispRepaint=true;
            wantBold=spec.bold;
        }
    } else if(leftBottom && IsAllProgramsLabel(norm)) {
        wantBold=true;
    }

    HFONT boldFont=wantBold?GetCachedBoldFontForDc(hdc):nullptr;
    HGDIOBJ oldFont=boldFont?SelectObject(hdc,boldFont):nullptr;
    if(leftBottom && IsAllProgramsLabel(norm)) {
        SIZE sz{};
        int measureLen=(cchText<0)?static_cast<int>(wcslen(pszText)):cchText;
        if(measureLen>0 && GetTextExtentPoint32W(hdc,pszText,measureLen,&sz)) {
            int rightX=pRect->left+sz.cx;
            g_xpPaintCtx.allProgramsTextRight=rightX;
            SetAllProgramsTextRight(g_xpPaintCtx.hwnd,rightX);
        }
    }
    tl_inXpHook=true;
    HRESULT hr=originalDrawThemeTextEx(hTheme,hdc,iPartId,iStateId,pszText,cchText,dwTextFlags,pRect,pOptions);
    tl_inXpHook=false;
    if(oldFont)SelectObject(hdc,oldFont);
    return hr;
}

int WINAPI DrawTextWHook(HDC hdc,LPCWSTR lpchText,int cchText,LPRECT lprc,UINT format) {
    if(g_unloading.load(std::memory_order_acquire) || tl_inXpHook || !g_xpPaintCtx.active || !lprc || !lpchText || (format & DT_CALCRECT))
        return originalDrawTextW(hdc,lpchText,cchText,lprc,format);

    bool rightCol=(lprc->left>=g_xpPaintCtx.dividerX && lprc->top>=g_xpPaintCtx.headerBottom && lprc->bottom<=g_xpPaintCtx.footerTop);
    bool leftBottom=(lprc->left<g_xpPaintCtx.dividerX && lprc->top>=g_xpPaintCtx.footerTop-MulDiv(50,g_xpPaintCtx.dpi,96) && lprc->bottom<=g_xpPaintCtx.footerTop);
    if(!rightCol && !leftBottom)
        return originalDrawTextW(hdc,lpchText,cchText,lprc,format);

    std::wstring norm=NormalizeMenuLabel(lpchText,cchText);
    bool wantBold=false;
    if(rightCol) {
        XpRightItemSpec spec=MatchXpRightColumnItem(norm);
        if(spec.matched) {
            int cy=(lprc->top+lprc->bottom)/2;
            if(RecordRightIconSlot(g_xpPaintCtx.hwnd,cy,spec.iconKey,g_xpPaintCtx.dpi))
                g_xpPaintCtx.needsCrispRepaint=true;
            wantBold=spec.bold;
        }
    } else if(leftBottom && IsAllProgramsLabel(norm)) {
        wantBold=true;
    }

    HFONT boldFont=wantBold?GetCachedBoldFontForDc(hdc):nullptr;
    HGDIOBJ oldFont=boldFont?SelectObject(hdc,boldFont):nullptr;
    if(leftBottom && IsAllProgramsLabel(norm)) {
        SIZE sz{};
        int measureLen=(cchText<0)?static_cast<int>(wcslen(lpchText)):cchText;
        if(measureLen>0 && GetTextExtentPoint32W(hdc,lpchText,measureLen,&sz)) {
            int rightX=lprc->left+sz.cx;
            g_xpPaintCtx.allProgramsTextRight=rightX;
            SetAllProgramsTextRight(g_xpPaintCtx.hwnd,rightX);
        }
    }
    tl_inXpHook=true;
    int res=originalDrawTextW(hdc,lpchText,cchText,lprc,format);
    tl_inXpHook=false;
    if(oldFont)SelectObject(hdc,oldFont);
    return res;
}

BOOL HandleRightColumnAlphaBlend(AlphaBlendFn orig,HDC hdcDest,int xDest,int yDest,int wDest,int hDest,HDC hdcSrc,int xSrc,int ySrc,int wSrc,int hSrc,BLENDFUNCTION ftn) {
    if(g_unloading.load(std::memory_order_acquire) || tl_inXpHook || !g_xpPaintCtx.active)
        return orig(hdcDest,xDest,yDest,wDest,hDest,hdcSrc,xSrc,ySrc,wSrc,hSrc,ftn);

    // Position the green All Programs arrow right after the localized label and <= x=144 so cascade at x=145 never hides it.
    int arrowMax=MulDiv(20,g_xpPaintCtx.dpi,96);
    if(wDest>0 && wDest<=arrowMax && hDest>0 && hDest<=arrowMax
        && yDest>=g_xpPaintCtx.footerTop-MulDiv(38,g_xpPaintCtx.dpi,96) && yDest<g_xpPaintCtx.footerTop
        && xDest>=g_xpPaintCtx.dividerX-MulDiv(36,g_xpPaintCtx.dpi,96) && xDest<g_xpPaintCtx.dividerX) {
        int maxRight=MulDiv(144,g_xpPaintCtx.dpi,96);
        int textRight=g_xpPaintCtx.allProgramsTextRight;
        int targetX=(textRight>0)?(textRight+MulDiv(6,g_xpPaintCtx.dpi,96)):MulDiv(129,g_xpPaintCtx.dpi,96);
        if(targetX+wDest>maxRight)targetX=maxRight-wDest;
        int bandCenter=g_xpPaintCtx.footerTop-MulDiv(17,g_xpPaintCtx.dpi,96);
        int targetY=bandCenter-hDest/2;
        tl_inXpHook=true;
        BOOL ok=orig(hdcDest,targetX,targetY,wDest,hDest,hdcSrc,xSrc,ySrc,wSrc,hSrc,ftn);
        tl_inXpHook=false;
        return ok;
    }

    int sz16=MulDiv(16,g_xpPaintCtx.dpi,96);
    if(wDest==sz16 && hDest==sz16 && wSrc==sz16 && hSrc==sz16
        && xDest>=g_xpPaintCtx.dividerX && xDest<g_xpPaintCtx.dividerX+MulDiv(40,g_xpPaintCtx.dpi,96)
        && yDest>=g_xpPaintCtx.headerBottom && yDest+hDest<=g_xpPaintCtx.footerTop) {
        int sz24=MulDiv(24,g_xpPaintCtx.dpi,96);
        int rx=xDest-(sz24-wDest)/2;
        int ry=yDest-(sz24-hDest)/2;
        const wchar_t* iconKey=LookupRightIconSlotKey(g_xpPaintCtx.hwnd,yDest+hDest/2,g_xpPaintCtx.dpi);
        HICON hIcon24=iconKey?GetCachedRightColumnIcon(iconKey,sz24):nullptr;
        if(hIcon24) {
            tl_inXpHook=true;
            BOOL ok=DrawIconEx(hdcDest,rx,ry,hIcon24,sz24,sz24,0,nullptr,DI_NORMAL);
            tl_inXpHook=false;
            if(ok)return TRUE;
        }
        tl_inXpHook=true;
        BOOL ok=orig(hdcDest,rx,ry,sz24,sz24,hdcSrc,xSrc,ySrc,wSrc,hSrc,ftn);
        tl_inXpHook=false;
        return ok;
    }
    return orig(hdcDest,xDest,yDest,wDest,hDest,hdcSrc,xSrc,ySrc,wSrc,hSrc,ftn);
}

BOOL WINAPI GdiAlphaBlendHook(HDC hdcDest,int xDest,int yDest,int wDest,int hDest,HDC hdcSrc,int xSrc,int ySrc,int wSrc,int hSrc,BLENDFUNCTION ftn) {
    return HandleRightColumnAlphaBlend(originalGdiAlphaBlend,hdcDest,xDest,yDest,wDest,hDest,hdcSrc,xSrc,ySrc,wSrc,hSrc,ftn);
}

BOOL WINAPI MsimgAlphaBlendHook(HDC hdcDest,int xDest,int yDest,int wDest,int hDest,HDC hdcSrc,int xSrc,int ySrc,int wSrc,int hSrc,BLENDFUNCTION ftn) {
    return HandleRightColumnAlphaBlend(originalMsimgAlphaBlend,hdcDest,xDest,yDest,wDest,hDest,hdcSrc,xSrc,ySrc,wSrc,hSrc,ftn);
}

HWND WINAPI CreateWindowExWHook(DWORD dwExStyle,LPCWSTR lpClassName,LPCWSTR lpWindowName,DWORD dwStyle,
    int X,int Y,int nWidth,int nHeight,HWND hWndParent,HMENU hMenu,HINSTANCE hInstance,LPVOID lpParam) {
    HWND hwnd=originalCreateWindowExW(dwExStyle,lpClassName,lpWindowName,dwStyle,X,Y,nWidth,nHeight,hWndParent,hMenu,hInstance,lpParam);
    if(!g_unloading.load(std::memory_order_acquire) && hwnd && enableXpStartFooter && footerLockInitialized && IsMenuContainerClass(hwnd)) {
        bool attachRoot=false;
        bool attachSubmenu1=false;
        EnterCriticalSection(&footerLock);
        PruneDeadMenuWindowsLocked();
        if(footerWindows.empty() && !IsMenuContainerClass(hWndParent)) {
            attachRoot=true;
        } else if(!footerWindows.empty() && submenuWindows.empty()) {
            attachSubmenu1=true;
        }
        LeaveCriticalSection(&footerLock);

        if(attachRoot) {
            if(SetWindowSubclass(hwnd,XpStartFooterSubclassProc,kXpFooterSubclassId,0)) {
                EnterCriticalSection(&footerLock);
                footerWindows.push_back({hwnd,0,0,0,{}});
                LeaveCriticalSection(&footerLock);
            }
        } else if(attachSubmenu1) {
            if(SetWindowSubclass(hwnd,XpSubmenuAnchorSubclassProc,kXpSubmenuSubclassId,0)) {
                EnterCriticalSection(&footerLock);
                submenuWindows.push_back(hwnd);
                LeaveCriticalSection(&footerLock);
            }
        }
    }
    return hwnd;
}

std::wstring LowerUnicode(const wchar_t* s) {
    if(!s || !*s)return L"";
    std::wstring r(s);
    CharLowerBuffW(r.data(),static_cast<DWORD>(r.size()));
    return r;
}

bool IsTaskbarContextMenu(HMENU menu) {
    if(!menu)return false;
    if(GetMenuState(menu,413,MF_BYCOMMAND)!=static_cast<UINT>(-1)) {
        const UINT siblingIds[]={420,424,403,404,405,407};
        for(UINT id:siblingIds) {
            if(GetMenuState(menu,id,MF_BYCOMMAND)!=static_cast<UINT>(-1))return true;
        }
    }
    // Fallback when explorer merges menu resource 205 via Shell_MergeMenus with a non-zero idCmdFirst offset.
    bool hasLock=false;
    bool hasAnchor=false;
    int count=GetMenuItemCount(menu);
    for(int pos=0;pos<count;++pos) {
        wchar_t label[256]{};MENUITEMINFOW item{sizeof(item)};
        item.fMask=MIIM_STRING;item.dwTypeData=label;item.cch=256;
        if(!GetMenuItemInfoW(menu,pos,TRUE,&item) || !label[0])continue;
        std::wstring stripped;
        for(wchar_t c:std::wstring(label))if(c!=L'&')stripped+=c;
        std::wstring text=LowerUnicode(stripped.c_str());
        if(text==L"lock the taskbar" || text==L"lock all taskbars"
            || text==L"\u0437\u0430\u043a\u0440\u0435\u043f\u0438\u0442\u044c \u043f\u0430\u043d\u0435\u043b\u044c \u0437\u0430\u0434\u0430\u0447")
            hasLock=true;
        if(text==L"taskbar settings"
            || text==L"\u043f\u0430\u0440\u0430\u043c\u0435\u0442\u0440\u044b \u043f\u0430\u043d\u0435\u043b\u0438 \u0437\u0430\u0434\u0430\u0447"
            || text==L"task manager"
            || text==L"\u0434\u0438\u0441\u043f\u0435\u0442\u0447\u0435\u0440 \u0437\u0430\u0434\u0430\u0447"
            || text==L"properties"
            || text==L"\u0441\u0432\u043e\u0439\u0441\u0442\u0432\u0430")
            hasAnchor=true;
        if(hasLock && hasAnchor)return true;
    }
    return false;
}

void CleanTaskbarMenu(HMENU menu) {
    const UINT modernIds[]={449,430,435,437,436,438,26128};
    for(UINT id:modernIds)DeleteMenu(menu,id,MF_BYCOMMAND);

    int removed=0;
    bool renamed413=false;
    bool renamed420=false;
    for(int position=GetMenuItemCount(menu)-1;position>=0;--position) {
        wchar_t label[256]{};MENUITEMINFOW item{sizeof(item)};
        item.fMask=MIIM_ID|MIIM_STRING;item.dwTypeData=label;item.cch=256;
        if(!GetMenuItemInfoW(menu,position,TRUE,&item))continue;
        std::wstring stripped;
        for(wchar_t c:std::wstring(label))if(c!=L'&')stripped+=c;
        std::wstring text=LowerUnicode(stripped.c_str());
        bool modern=text==L"search" || text==L"\u043f\u043e\u0438\u0441\u043a"
            || text.find(L"cortana")!=std::wstring::npos
            || text.find(L"\u043a\u043e\u0440\u0442\u0430\u043d")!=std::wstring::npos
            || text.find(L"task view")!=std::wstring::npos
            || text.find(L"\u043f\u0440\u043e\u0441\u043c\u043e\u0442\u0440")!=std::wstring::npos
            || text.find(L"windows ink")!=std::wstring::npos
            || text.find(L"touch keyboard")!=std::wstring::npos
            || text.find(L"\u0441\u0435\u043d\u0441\u043e\u0440\u043d\u043e\u0439 \u043a\u043b\u0430\u0432\u0438\u0430\u0442\u0443\u0440")!=std::wstring::npos
            || text.find(L"\u0441\u0435\u043d\u0441\u043e\u0440\u043d\u0443\u044e \u043a\u043b\u0430\u0432\u0438\u0430\u0442\u0443\u0440")!=std::wstring::npos
            || text.find(L"people")!=std::wstring::npos
            || text.find(L"\u043b\u044e\u0434\u0438")!=std::wstring::npos
            || text.find(L"\u043b\u044e\u0434\u0435\u0439")!=std::wstring::npos
            || text.find(L"news and interests")!=std::wstring::npos
            || text.find(L"\u043d\u043e\u0432\u043e\u0441\u0442\u0438 \u0438 \u0438\u043d\u0442\u0435\u0440\u0435\u0441\u044b")!=std::wstring::npos
            || text.find(L"copilot")!=std::wstring::npos
            || text.find(L"meet now")!=std::wstring::npos
            || text.find(L"\u043f\u0440\u043e\u0432\u0435\u0441\u0442\u0438 \u0441\u043e\u0431\u0440\u0430\u043d\u0438\u0435")!=std::wstring::npos;
        if(modern){DeleteMenu(menu,position,MF_BYPOSITION);++removed;continue;}
        if(item.wID==413 || text==L"taskbar settings" || text==L"\u043f\u0430\u0440\u0430\u043c\u0435\u0442\u0440\u044b \u043f\u0430\u043d\u0435\u043b\u0438 \u0437\u0430\u0434\u0430\u0447") {
            // Rename BY POSITION (fByPosition=TRUE): eradicate-immersive-menus swallows SetMenuItemInfoW when !fByPosition && item==413.
            wchar_t russian[]=L"\u0421\u0432\u043e\u0439\u0441\u0442\u0432\u0430",english[]=L"Properties";
            MENUITEMINFOW replacement{sizeof(replacement)};replacement.fMask=MIIM_STRING;
            replacement.dwTypeData=UseRussianLabels()?russian:english;
            SetMenuItemInfoW(menu,position,TRUE,&replacement);
            renamed413=true;
        } else if(item.wID==420 || text==L"task manager" || text==L"\u0434\u0438\u0441\u043f\u0435\u0442\u0447\u0435\u0440 \u0437\u0430\u0434\u0430\u0447") {
            wchar_t russian[]=L"\u0417\u0430\u043f\u0443\u0441\u0442\u0438\u0442\u044c \u0434\u0438\u0441\u043f\u0435\u0442\u0447\u0435\u0440 \u0437\u0430\u0434\u0430\u0447",english[]=L"Start Task Manager";
            MENUITEMINFOW replacement{sizeof(replacement)};replacement.fMask=MIIM_STRING;
            replacement.dwTypeData=UseRussianLabels()?russian:english;
            SetMenuItemInfoW(menu,position,TRUE,&replacement);
            renamed420=true;
        }
    }
    bool previousSeparator=true;
    for(int position=0;position<GetMenuItemCount(menu);) {
        MENUITEMINFOW item{sizeof(item)};item.fMask=MIIM_FTYPE;
        if(!GetMenuItemInfoW(menu,position,TRUE,&item))break;
        bool separator=(item.fType&MFT_SEPARATOR)!=0;
        if(separator && (previousSeparator || position==GetMenuItemCount(menu)-1)){DeleteMenu(menu,position,MF_BYPOSITION);continue;}
        previousSeparator=separator;++position;
    }
    Wh_Log(L"CleanTaskbarMenu: removed=%d renamed413=%d renamed420=%d remaining=%d",
        removed,renamed413?1:0,renamed420?1:0,GetMenuItemCount(menu));
}

void CollapseMenuSeparators(HMENU menu) {
    bool previousSeparator=true;
    for(int position=0;position<GetMenuItemCount(menu);) {
        MENUITEMINFOW item{sizeof(item)};item.fMask=MIIM_FTYPE;
        if(!GetMenuItemInfoW(menu,position,TRUE,&item))break;
        bool separator=(item.fType&MFT_SEPARATOR)!=0;
        if(separator && (previousSeparator || position==GetMenuItemCount(menu)-1)){DeleteMenu(menu,position,MF_BYPOSITION);continue;}
        previousSeparator=separator;++position;
    }
}

bool IsShellFolderOrItemContextMenu(HMENU menu) {
    if(!menu || IsTaskbarContextMenu(menu))return false;
    bool hasOpen=false;
    bool hasProperties=false;
    int count=GetMenuItemCount(menu);
    for(int pos=0;pos<count;++pos) {
        wchar_t label[256]{};MENUITEMINFOW item{sizeof(item)};
        item.fMask=MIIM_STRING;item.dwTypeData=label;item.cch=256;
        if(!GetMenuItemInfoW(menu,pos,TRUE,&item) || !label[0])continue;
        std::wstring stripped;
        for(wchar_t c:std::wstring(label))if(c!=L'&')stripped+=c;
        std::wstring text=LowerUnicode(stripped.c_str());
        if(text==L"open" || text==L"\u043e\u0442\u043a\u0440\u044b\u0442\u044c")
            hasOpen=true;
        if(text==L"properties" || text==L"\u0441\u0432\u043e\u0439\u0441\u0442\u0432\u0430")
            hasProperties=true;
        if(hasOpen && hasProperties)return true;
    }
    return false;
}

void CleanShellItemContextMenu(HMENU menu) {
    int removed=0;
    for(int position=GetMenuItemCount(menu)-1;position>=0;--position) {
        wchar_t label[256]{};MENUITEMINFOW item{sizeof(item)};
        item.fMask=MIIM_STRING;item.dwTypeData=label;item.cch=256;
        if(!GetMenuItemInfoW(menu,position,TRUE,&item) || !label[0])continue;
        std::wstring stripped;
        for(wchar_t c:std::wstring(label))if(c!=L'&')stripped+=c;
        std::wstring text=LowerUnicode(stripped.c_str());
        // Strictly preserve Microsoft Defender scan entries and standard Windows 7 verbs.
        if(text.find(L"defender")!=std::wstring::npos)
            continue;
        bool clutter=(text.find(L"pin to start menu (open-shell)")!=std::wstring::npos)
            || (text.find(L"\u0437\u0430\u043a\u0440\u0435\u043f\u0438\u0442\u044c \u0432 \u043c\u0435\u043d\u044e \u043f\u0443\u0441\u043a (open-shell)")!=std::wstring::npos)
            || (text.find(L"pin to quick access")!=std::wstring::npos)
            || (text.find(L"\u0437\u0430\u043a\u0440\u0435\u043f\u0438\u0442\u044c \u043d\u0430 \u043f\u0430\u043d\u0435\u043b\u0438 \u0431\u044b\u0441\u0442\u0440\u043e\u0433\u043e \u0434\u043e\u0441\u0442\u0443\u043f\u0430")!=std::wstring::npos)
            || (text==L"pin to start")
            || (text==L"\u0437\u0430\u043a\u0440\u0435\u043f\u0438\u0442\u044c \u043d\u0430 \u043d\u0430\u0447\u0430\u043b\u044c\u043d\u043e\u043c \u044d\u043a\u0440\u0430\u043d\u0435");
        if(clutter) {
            DeleteMenu(menu,position,MF_BYPOSITION);
            ++removed;
        }
    }
    if(removed>0) {
        CollapseMenuSeparators(menu);
        Wh_Log(L"CleanShellItemContextMenu: removed=%d remaining=%d",removed,GetMenuItemCount(menu));
    }
}

BOOL WINAPI TrackPopupMenuExHook(HMENU menu,UINT flags,int x,int y,HWND hwnd,LPTPMPARAMS params) {
    if(menu) {
        if(IsTaskbarContextMenu(menu))CleanTaskbarMenu(menu);
        else if(!enableXpStartFooter && IsShellFolderOrItemContextMenu(menu))CleanShellItemContextMenu(menu);
    }
    return originalTrackPopupMenuEx(menu,flags,x,y,hwnd,params);
}

BOOL WINAPI TrackPopupMenuHook(HMENU menu,UINT flags,int x,int y,int reserved,HWND hwnd,const RECT* prcRect) {
    if(menu) {
        if(IsTaskbarContextMenu(menu))CleanTaskbarMenu(menu);
        else if(!enableXpStartFooter && IsShellFolderOrItemContextMenu(menu))CleanShellItemContextMenu(menu);
    }
    return originalTrackPopupMenu(menu,flags,x,y,reserved,hwnd,prcRect);
}

BOOL WINAPI NtUserTrackPopupMenuExHook(HMENU menu,UINT flags,int x,int y,HWND hwnd,LPTPMPARAMS params) {
    if(menu) {
        if(IsTaskbarContextMenu(menu))CleanTaskbarMenu(menu);
        else if(!enableXpStartFooter && IsShellFolderOrItemContextMenu(menu))CleanShellItemContextMenu(menu);
    }
    return originalNtUserTrackPopupMenuEx(menu,flags,x,y,hwnd,params);
}

bool IsUnassociatedRegularFile(const std::wstring& rawPath) {
    if(rawPath.empty())return false;
    std::wstring path=rawPath;
    while(!path.empty() && (path.front()==L' ' || path.front()==L'\t' || path.front()==L'"'))path.erase(path.begin());
    while(!path.empty() && (path.back()==L' ' || path.back()==L'\t' || path.back()==L'"'))path.pop_back();
    if(path.empty())return false;
    DWORD attrs=GetFileAttributesW(path.c_str());
    if(attrs==INVALID_FILE_ATTRIBUTES || (attrs&FILE_ATTRIBUTE_DIRECTORY))return false;
    size_t slash=path.find_last_of(L"\\/");
    size_t dot=path.find_last_of(L'.');
    if(dot==std::wstring::npos || (slash!=std::wstring::npos && dot<slash) || dot+1>=path.size())return false;
    std::wstring ext=LowerUnicode(path.c_str()+dot);
    static const wchar_t* const skipExts[]={
        L".exe",L".com",L".bat",L".cmd",L".lnk",L".url",L".msc",L".cpl",
        L".msi",L".msp",L".vbs",L".vbe",L".js",L".jse",L".wsf",L".wsh",
        L".ps1",L".scr",L".pif",L".reg",L".inf",L".hta",L".jar",
        L".appref-ms",L".library-ms",L".search-ms",L".theme",L".themepack",
        L".deskthemepack",L".msstyles"
    };
    for(const wchar_t* skip:skipExts)if(ext==skip)return false;

    const ASSOCF flags=ASSOCF_INIT_IGNOREUNKNOWN|ASSOCF_NOFIXUPS;
    const ASSOCSTR queries[]={ASSOCSTR_COMMAND,ASSOCSTR_APPID,ASSOCSTR_EXECUTABLE};
    for(ASSOCSTR q:queries) {
        DWORD cch=0;
        HRESULT hr=AssocQueryStringW(flags,q,ext.c_str(),L"open",nullptr,&cch);
        if(SUCCEEDED(hr) && cch>0)return false;
    }
    return true;
}

int TryInvokeInProcessOpenWith(HWND hwnd,const std::wstring& path) {
    static thread_local bool tl_inOpenWith=false;
    if(tl_inOpenWith || !IsExplorerProcess())return 0;
    HMODULE shell=GetModuleHandleW(L"shell32.dll");
    if(!shell)return 0;
    using SHOpenWithDialogFn=HRESULT(WINAPI*)(HWND,const OPENASINFO*);
    auto fn=reinterpret_cast<SHOpenWithDialogFn>(GetProcAddress(shell,"SHOpenWithDialog"));
    if(!fn)return 0;
    OPENASINFO oai{};
    oai.pcszFile=path.c_str();
    oai.pcszClass=nullptr;
    oai.oaifInFlags=OAIF_ALLOW_REGISTRATION|OAIF_REGISTER_EXT|OAIF_EXEC;
    tl_inOpenWith=true;
    HRESULT hr=fn(hwnd,&oai);
    tl_inOpenWith=false;
    if(hr==S_OK)return 1;
    if(hr==HRESULT_FROM_WIN32(ERROR_CANCELLED))return -1;
    return 0;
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
Destination Route(LPCWSTR file,LPCWSTR arguments=nullptr) {
    if(!file)return {};
    std::wstring uri=TrimLower(file);
    std::wstring argsTrimmed=TrimLower(arguments);
    if(uri==L"ms-settings:" && argsTrimmed.empty())
        return {L"control.exe",nullptr};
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
    if(info && (!info->lpVerb || !*info->lpVerb || !_wcsicmp(info->lpVerb,L"open"))) {
        Destination route = info->lpFile ? Route(info->lpFile,info->lpParameters) : Destination{};
        if(route.file) {
            auto copy=*info;
            copy.lpFile=route.file;copy.lpParameters=route.arguments;
            // The replacement is a file path, never a caller-supplied PIDL.
            copy.fMask&=~(SEE_MASK_INVOKEIDLIST|SEE_MASK_IDLIST);
            copy.lpIDList=nullptr;
            BOOL result=originalEx(&copy);
            if(result){info->hInstApp=copy.hInstApp;info->hProcess=copy.hProcess;return TRUE;}
        } else if(IsExplorerProcess() && !(info->fMask&(SEE_MASK_CLASSNAME|SEE_MASK_CLASSKEY)) && (!info->lpParameters || !*info->lpParameters)) {
            std::wstring candidate;
            if(info->lpFile && *info->lpFile) {
                candidate=info->lpFile;
            } else if((info->fMask&(SEE_MASK_IDLIST|SEE_MASK_INVOKEIDLIST)) && info->lpIDList) {
                wchar_t buf[MAX_PATH]{};
                if(SHGetPathFromIDListW(reinterpret_cast<LPCITEMIDLIST>(info->lpIDList),buf))
                    candidate=buf;
            }
            if(!candidate.empty() && IsUnassociatedRegularFile(candidate)) {
                int outcome=TryInvokeInProcessOpenWith(info->hwnd,candidate);
                if(outcome==1){info->hInstApp=reinterpret_cast<HINSTANCE>(33);info->hProcess=nullptr;return TRUE;}
                if(outcome==-1){info->hInstApp=reinterpret_cast<HINSTANCE>(SE_ERR_NOASSOC);info->hProcess=nullptr;SetLastError(ERROR_CANCELLED);return FALSE;}
            }
        }
    }
    return originalEx(info);
}
HINSTANCE WINAPI ExecuteHook(HWND window,LPCWSTR verb,LPCWSTR file,LPCWSTR arguments,LPCWSTR directory,INT show) {
    bool isOpen=(!verb || !*verb || !_wcsicmp(verb,L"open"));
    auto route=isOpen?Route(file,arguments):Destination{};
    if(route.file) {
        HINSTANCE result=original(window,verb,route.file,route.arguments,directory,show);
        if(reinterpret_cast<INT_PTR>(result)>32)return result;
    } else if(isOpen && IsExplorerProcess() && file && *file && (!arguments || !*arguments) && IsUnassociatedRegularFile(file)) {
        int outcome=TryInvokeInProcessOpenWith(window,file);
        if(outcome==1)return reinterpret_cast<HINSTANCE>(33);
        if(outcome==-1){SetLastError(ERROR_CANCELLED);return reinterpret_cast<HINSTANCE>(SE_ERR_NOASSOC);}
    }
    return original(window,verb,file,arguments,directory,show);
}
BOOL Wh_ModInit() {
    useOwnTaskbarDialog=Wh_GetIntSetting(L"useOwnTaskbarDialog")!=0;
    enableXpStartFooter=Wh_GetIntSetting(L"enableXpStartFooter")!=0;
    auto setting=Wh_GetStringSetting(L"controller");controller=setting;Wh_FreeStringSetting(setting);
    auto lang=Wh_GetStringSetting(L"uiLanguage");uiLanguage=lang;Wh_FreeStringSetting(lang);
    for(auto& c:uiLanguage)c=std::towlower(c);
    // A missing controller only disables custom dialog routes; all other exact routes remain useful.
    auto shell=GetModuleHandleW(L"shell32.dll");
    if(!shell)shell=LoadLibraryW(L"shell32.dll");
    if(!shell)return FALSE;
    bool ok = Wh_SetFunctionHook(reinterpret_cast<void*>(GetProcAddress(shell,"ShellExecuteExW")),reinterpret_cast<void*>(ExecuteExHook),reinterpret_cast<void**>(&originalEx))
        && Wh_SetFunctionHook(reinterpret_cast<void*>(GetProcAddress(shell,"ShellExecuteW")),reinterpret_cast<void*>(ExecuteHook),reinterpret_cast<void**>(&original));
    if(ok && IsExplorerProcess()) {
        auto user32=GetModuleHandleW(L"user32.dll");
        if(!user32)user32=LoadLibraryW(L"user32.dll");
        auto pTrackPopupMenuEx=user32?GetProcAddress(user32,"TrackPopupMenuEx"):nullptr;
        if(pTrackPopupMenuEx)
            ok = Wh_SetFunctionHook(reinterpret_cast<void*>(pTrackPopupMenuEx),reinterpret_cast<void*>(TrackPopupMenuExHook),reinterpret_cast<void**>(&originalTrackPopupMenuEx));
        auto pTrackPopupMenu=user32?GetProcAddress(user32,"TrackPopupMenu"):nullptr;
        if(ok && pTrackPopupMenu)
            ok = Wh_SetFunctionHook(reinterpret_cast<void*>(pTrackPopupMenu),reinterpret_cast<void*>(TrackPopupMenuHook),reinterpret_cast<void**>(&originalTrackPopupMenu));
        bool hookedWin32u=false;
        if(auto win32u=GetModuleHandleW(L"win32u.dll")) {
            if(auto pNtTrack=GetProcAddress(win32u,"NtUserTrackPopupMenuEx")) {
                hookedWin32u = Wh_SetFunctionHook(reinterpret_cast<void*>(pNtTrack),reinterpret_cast<void*>(NtUserTrackPopupMenuExHook),reinterpret_cast<void**>(&originalNtUserTrackPopupMenuEx))!=0;
            }
        }
        Wh_Log(L"winmim-shell-behavior init explorer: tpmEx=%d tpm=%d ntUserTpmEx=%d lang=%s",
            originalTrackPopupMenuEx?1:0,originalTrackPopupMenu?1:0,hookedWin32u?1:0,uiLanguage.c_str());
    }
    if(ok && enableXpStartFooter && IsStartMenuHostProcess()) {
        InitializeCriticalSection(&footerLock);
        footerLockInitialized=true;
        ok = Wh_SetFunctionHook(reinterpret_cast<void*>(CreateWindowExW),reinterpret_cast<void*>(CreateWindowExWHook),reinterpret_cast<void**>(&originalCreateWindowExW));
        if(ok) {
            if(auto uxtheme=GetModuleHandleW(L"uxtheme.dll"); !uxtheme)uxtheme=LoadLibraryW(L"uxtheme.dll");
            if(auto uxtheme=GetModuleHandleW(L"uxtheme.dll")) {
                if(auto pDrawThemeTextEx=GetProcAddress(uxtheme,"DrawThemeTextEx"))
                    Wh_SetFunctionHook(reinterpret_cast<void*>(pDrawThemeTextEx),reinterpret_cast<void*>(DrawThemeTextExHook),reinterpret_cast<void**>(&originalDrawThemeTextEx));
            }
            if(auto user32=GetModuleHandleW(L"user32.dll")) {
                if(auto pDrawTextW=GetProcAddress(user32,"DrawTextW"))
                    Wh_SetFunctionHook(reinterpret_cast<void*>(pDrawTextW),reinterpret_cast<void*>(DrawTextWHook),reinterpret_cast<void**>(&originalDrawTextW));
            }
            void* pGdiAlpha=nullptr;
            if(auto gdi32=GetModuleHandleW(L"gdi32.dll")) {
                pGdiAlpha=reinterpret_cast<void*>(GetProcAddress(gdi32,"GdiAlphaBlend"));
                if(pGdiAlpha)
                    Wh_SetFunctionHook(pGdiAlpha,reinterpret_cast<void*>(GdiAlphaBlendHook),reinterpret_cast<void**>(&originalGdiAlphaBlend));
            }
            if(auto msimg32=GetModuleHandleW(L"msimg32.dll"); !msimg32)msimg32=LoadLibraryW(L"msimg32.dll");
            if(auto msimg32=GetModuleHandleW(L"msimg32.dll")) {
                void* pMsimgAlpha=reinterpret_cast<void*>(GetProcAddress(msimg32,"AlphaBlend"));
                if(pMsimgAlpha && pMsimgAlpha!=pGdiAlpha)
                    Wh_SetFunctionHook(pMsimgAlpha,reinterpret_cast<void*>(MsimgAlphaBlendHook),reinterpret_cast<void**>(&originalMsimgAlphaBlend));
            }
        }
    }
    if(ok && enableXpStartFooter && IsExplorerProcess() && !controller.empty()) {
        themeWatcherThread=CreateThread(nullptr,0,ThemeWatcherMain,nullptr,0,nullptr);
    }
    return ok;
}

void Wh_ModUninit() {
    g_unloading.store(true,std::memory_order_release);
    HWND watcher=g_themeWatcherWindow.load(std::memory_order_acquire);
    if(watcher) {
        PostMessageW(watcher,WM_CLOSE,0,0);
    }
    if(themeWatcherThread) {
        WaitForSingleObject(themeWatcherThread,INFINITE);
        CloseHandle(themeWatcherThread);
        themeWatcherThread=nullptr;
    }
    if(footerLockInitialized) {
        std::vector<HWND> remainingRoots;
        std::vector<HWND> remainingSubmenus;
        EnterCriticalSection(&footerLock);
        for(const auto& item:footerWindows)remainingRoots.push_back(item.hwnd);
        footerWindows.clear();
        remainingSubmenus=std::move(submenuWindows);
        submenuWindows.clear();
        LeaveCriticalSection(&footerLock);
        for(HWND hwnd:remainingSubmenus) {
            if(IsWindow(hwnd))RemoveWindowSubclass(hwnd,XpSubmenuAnchorSubclassProc,kXpSubmenuSubclassId);
        }
        for(HWND hwnd:remainingRoots) {
            if(IsWindow(hwnd))RemoveWindowSubclass(hwnd,XpStartFooterSubclassProc,kXpFooterSubclassId);
        }
        EnterCriticalSection(&footerLock);
        for(auto& f:cachedBoldFonts)if(f.font)DeleteObject(f.font);
        cachedBoldFonts.clear();
        for(auto& ic:cachedRightIcons)if(ic.icon)DestroyIcon(ic.icon);
        cachedRightIcons.clear();
        LeaveCriticalSection(&footerLock);
        DeleteCriticalSection(&footerLock);
        footerLockInitialized=false;
    }
    if(cachedLogoffIcon){DestroyIcon(cachedLogoffIcon);cachedLogoffIcon=nullptr;}
    if(cachedShutdownIcon){DestroyIcon(cachedShutdownIcon);cachedShutdownIcon=nullptr;}
    cachedIconSize=0;
}
