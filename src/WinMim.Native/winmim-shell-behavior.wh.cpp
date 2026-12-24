// Original WinMim code, GPL-3.0. Windows 10 LTSC 2021 lab profile.
// No r8p implementation is used here.
#define _WIN32_WINNT 0x0A00
#include <windows.h>
#include <commctrl.h>
#include <shellapi.h>
#include <shlobj.h>
#include <shlwapi.h>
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

std::wstring controller;
bool useOwnTaskbarDialog=true;
bool enableXpStartFooter=false;
std::wstring uiLanguage;

HANDLE themeWatcherThread=nullptr;
HWND themeWatcherWindow=nullptr;
constexpr UINT_PTR kThemeSyncTimerId=1;

constexpr UINT_PTR kXpFooterSubclassId=0x574D5850;
CRITICAL_SECTION footerLock;
bool footerLockInitialized=false;
struct FooterWindowState {
    HWND hwnd=nullptr;
    int hotButton=0;
};
std::vector<FooterWindowState> footerWindows;
HICON cachedLogoffIcon=nullptr;
HICON cachedShutdownIcon=nullptr;
int cachedIconSize=0;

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

void RemoveFooterWindow(HWND hwnd) {
    if(!footerLockInitialized)return;
    EnterCriticalSection(&footerLock);
    for(auto it=footerWindows.begin();it!=footerWindows.end();++it) {
        if(it->hwnd==hwnd){footerWindows.erase(it);break;}
    }
    LeaveCriticalSection(&footerLock);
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
    out.footerH=MulDiv(42,out.dpi,96);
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
    int iconGap=MulDiv(3,out.dpi,96);
    int btnGap=MulDiv(8,out.dpi,96);
    int rightMargin=MulDiv(10,out.dpi,96);
    int btnH=MulDiv(30,out.dpi,96);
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

void PaintXpFooterOverlay(HWND hwnd,HDC hdc) {
    if(!hdc)return;
    XpFooterLayout lay=ComputeXpFooterLayout(hwnd);
    if(!lay.valid)return;

    int saved=SaveDC(hdc);
    COLORREF sample=GetPixel(hdc,(lay.footerRect.left+lay.footerRect.right)/2,(lay.footerRect.top+lay.footerRect.bottom)/2);
    bool darkText=false;
    if(sample!=CLR_INVALID) {
        int lum=(299*GetRValue(sample)+587*GetGValue(sample)+114*GetBValue(sample))/1000;
        darkText=lum>170;
    }

    EnsureFooterIcons(lay.iconSz);
    int hot=GetFooterHotButton(hwnd);

    HFONT normalFont=CreateFontW(-MulDiv(8,lay.dpi,72),0,0,0,FW_NORMAL,FALSE,FALSE,FALSE,
        DEFAULT_CHARSET,OUT_DEFAULT_PRECIS,CLIP_DEFAULT_PRECIS,CLEARTYPE_QUALITY,DEFAULT_PITCH|FF_SWISS,L"Tahoma");
    HFONT hotFont=CreateFontW(-MulDiv(8,lay.dpi,72),0,0,0,FW_NORMAL,FALSE,TRUE,FALSE,
        DEFAULT_CHARSET,OUT_DEFAULT_PRECIS,CLIP_DEFAULT_PRECIS,CLEARTYPE_QUALITY,DEFAULT_PITCH|FF_SWISS,L"Tahoma");
    SetBkMode(hdc,TRANSPARENT);

    struct BtnDraw { int id; const RECT* box; const RECT* iconRc; RECT textRc; HICON icon; const wchar_t* text; };
    BtnDraw buttons[2]={
        {1,&lay.logoffRect,&lay.logoffIconRect,lay.logoffTextRect,cachedLogoffIcon,lay.logoffText},
        {2,&lay.shutdownRect,&lay.shutdownIconRect,lay.shutdownTextRect,cachedShutdownIcon,lay.shutdownText},
    };
    for(auto& b:buttons) {
        bool isHot=(hot==b.id);
        if(isHot) {
            HPEN pen=CreatePen(PS_SOLID,1,darkText?RGB(105,112,132):RGB(210,232,255));
            HGDIOBJ oldPen=SelectObject(hdc,pen);
            HGDIOBJ oldBrush=SelectObject(hdc,GetStockObject(NULL_BRUSH));
            RoundRect(hdc,b.box->left,b.box->top,b.box->right,b.box->bottom,4,4);
            SelectObject(hdc,oldBrush);
            SelectObject(hdc,oldPen);
            DeleteObject(pen);
        }
        if(b.icon) {
            DrawIconEx(hdc,b.iconRc->left,b.iconRc->top,b.icon,lay.iconSz,lay.iconSz,0,nullptr,DI_NORMAL);
        }
        HFONT useFont=(isHot && hotFont)?hotFont:normalFont;
        if(useFont)SelectObject(hdc,useFont);
        if(!darkText) {
            RECT shadowRc=b.textRc;
            OffsetRect(&shadowRc,1,1);
            SetTextColor(hdc,RGB(10,36,106));
            DrawTextW(hdc,b.text,-1,&shadowRc,DT_SINGLELINE|DT_VCENTER|DT_LEFT|DT_NOPREFIX);
            SetTextColor(hdc,RGB(255,255,255));
        } else {
            SetTextColor(hdc,RGB(0,0,0));
        }
        DrawTextW(hdc,b.text,-1,&b.textRc,DT_SINGLELINE|DT_VCENTER|DT_LEFT|DT_NOPREFIX);
    }

    if(normalFont)DeleteObject(normalFont);
    if(hotFont)DeleteObject(hotFont);
    RestoreDC(hdc,saved);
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

LRESULT CALLBACK XpStartFooterSubclassProc(HWND hwnd,UINT uMsg,WPARAM wParam,LPARAM lParam,UINT_PTR uIdSubclass,DWORD_PTR) {
    switch(uMsg) {
        case WM_PAINT: {
            LRESULT res=DefSubclassProc(hwnd,uMsg,wParam,lParam);
            HDC hdc=GetDC(hwnd);
            if(hdc) {
                PaintXpFooterOverlay(hwnd,hdc);
                ReleaseDC(hwnd,hdc);
            }
            return res;
        }
        case WM_PRINTCLIENT: {
            LRESULT res=DefSubclassProc(hwnd,uMsg,wParam,lParam);
            PaintXpFooterOverlay(hwnd,reinterpret_cast<HDC>(wParam));
            return res;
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

bool IsMenuContainerClass(HWND hwnd) {
    if(!hwnd)return false;
    wchar_t cls[64]{};
    int len=GetClassNameW(hwnd,cls,64);
    return len>0 && !_wcsicmp(cls,L"OpenShell.CMenuContainer");
}

HWND WINAPI CreateWindowExWHook(DWORD dwExStyle,LPCWSTR lpClassName,LPCWSTR lpWindowName,DWORD dwStyle,
    int X,int Y,int nWidth,int nHeight,HWND hWndParent,HMENU hMenu,HINSTANCE hInstance,LPVOID lpParam) {
    HWND hwnd=originalCreateWindowExW(dwExStyle,lpClassName,lpWindowName,dwStyle,X,Y,nWidth,nHeight,hWndParent,hMenu,hInstance,lpParam);
    if(hwnd && enableXpStartFooter && IsMenuContainerClass(hwnd) && !IsMenuContainerClass(hWndParent)) {
        if(SetWindowSubclass(hwnd,XpStartFooterSubclassProc,kXpFooterSubclassId,0)) {
            EnterCriticalSection(&footerLock);
            footerWindows.push_back({hwnd,0});
            LeaveCriticalSection(&footerLock);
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
    }
    if(ok && enableXpStartFooter && IsExplorerProcess() && !controller.empty()) {
        themeWatcherThread=CreateThread(nullptr,0,ThemeWatcherMain,nullptr,0,nullptr);
    }
    return ok;
}

void Wh_ModUninit() {
    if(footerLockInitialized) {
        std::vector<HWND> remaining;
        EnterCriticalSection(&footerLock);
        for(const auto& item:footerWindows)remaining.push_back(item.hwnd);
        footerWindows.clear();
        LeaveCriticalSection(&footerLock);
        for(HWND hwnd:remaining) {
            if(IsWindow(hwnd))RemoveWindowSubclass(hwnd,XpStartFooterSubclassProc,kXpFooterSubclassId);
        }
        DeleteCriticalSection(&footerLock);
        footerLockInitialized=false;
    }
    if(cachedLogoffIcon){DestroyIcon(cachedLogoffIcon);cachedLogoffIcon=nullptr;}
    if(cachedShutdownIcon){DestroyIcon(cachedShutdownIcon);cachedShutdownIcon=nullptr;}
    cachedIconSize=0;
    if(themeWatcherWindow) {
        PostMessageW(themeWatcherWindow,WM_CLOSE,0,0);
    }
    if(themeWatcherThread) {
        WaitForSingleObject(themeWatcherThread,2000);
        CloseHandle(themeWatcherThread);
        themeWatcherThread=nullptr;
    }
}
