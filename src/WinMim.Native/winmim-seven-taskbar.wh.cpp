// ==WindhawkMod==
// @id              winmim-seven-taskbar
// @name            WinMim: Windows 7 Aero taskbar buttons
// @description     Renders Windows 7 Aero glossy taskbar buttons, scales large taskbar icons to 32px inside 60px slots, restores 15px Show Desktop Aero Peek button on initial apply, fixes thumbnail close-bar overlap and dark-mode flyout chrome, applies Aero glass frame and fallback Customize link to tray overflow.
// @version         0.8.14
// @author          WinMim contributors
// @license         GPL-3.0
// @include         explorer.exe
// @architecture    x86-64
// @compilerOptions -luxtheme -ldwmapi -lcomctl32 -lgdi32 -luser32 -lshell32 -lole32 -ladvapi32
// ==/WindhawkMod==

#include <windows.h>
#include <cmath>

enum class WinMimButtonVisualState : int
{
    PinnedNormal = 0,
    PinnedHot = 1,
    PinnedPressed = 2,
    RunningNormal = 3,
    RunningHot = 4,
    RunningPressed = 5,
    ActiveNormal = 6,
    ActiveHot = 7,
    ActivePressed = 8
};

static WinMimButtonVisualState WinMimComputeTaskButtonState(bool isPinned, bool isActive, bool isHot, bool isPressed)
{
    if (isPinned)
        return isPressed ? WinMimButtonVisualState::PinnedPressed
            : (isHot ? WinMimButtonVisualState::PinnedHot : WinMimButtonVisualState::PinnedNormal);
    if (isActive)
        return isPressed ? WinMimButtonVisualState::ActivePressed
            : (isHot ? WinMimButtonVisualState::ActiveHot : WinMimButtonVisualState::ActiveNormal);
    return isPressed ? WinMimButtonVisualState::RunningPressed
        : (isHot ? WinMimButtonVisualState::RunningHot : WinMimButtonVisualState::RunningNormal);
}

static int WinMimComputeTaskButtonSlotWidth(int dpi, bool largeIcons)
{
    return MulDiv(largeIcons ? 56 : 44, dpi, 96);
}

static bool WinMimIsEligibleThumbnailBlurRect(const RECT& rcWnd, const RECT& rcMonitor)
{
    const int w = rcWnd.right - rcWnd.left;
    const int h = rcWnd.bottom - rcWnd.top;
    const int monW = rcMonitor.right - rcMonitor.left;
    const int monH = rcMonitor.bottom - rcMonitor.top;
    if (monW <= 0 || monH <= 0 || w < 24 || h < 24)
        return false;
    // Never blur or shift a full-width / full-screen thumbnail host container (e.g. TaskListOverlayWnd 1024x246).
    return w < (monW * 3) / 4 && h < (monH * 2) / 3;
}

static void WinMimAdjustTaskListWindowPos(
    WINDOWPOS& wp, const RECT& rcCurInParent, bool hasCur, bool horizontal, int dpi, int extraRightReserve = 0)
{
    (void)rcCurInParent;
    (void)hasCur;
    if (!horizontal)
        return;
    const int extra = MulDiv(10, dpi, 96) + (extraRightReserve > 0 ? extraRightReserve : 0);
    if (!(wp.flags & SWP_NOSIZE) && wp.cx > extra + 32)
        wp.cx -= extra;
    // Non-accumulating +3px leading gap so pinned icons center at 90/151/212 (Win7 SP1).
    const int lead = MulDiv(3, dpi, 96);
    if (!(wp.flags & SWP_NOMOVE) && wp.x < lead)
    {
        const int delta = lead - wp.x;
        wp.x = lead;
        if (!(wp.flags & SWP_NOSIZE) && wp.cx > delta + 32)
            wp.cx -= delta;
    }
}

static RECT WinMimClampRectToVisibleTray(const RECT& rcParent, int trayVisibleExtent, bool horizontal)
{
    RECT out = rcParent;
    if (trayVisibleExtent > 0)
    {
        if (horizontal && out.right > trayVisibleExtent)
            out.right = trayVisibleExtent;
        else if (!horizontal && out.bottom > trayVisibleExtent)
            out.bottom = trayVisibleExtent;
    }
    return out;
}

static int WinMimComputeTrayNotifyMinWidth(int leftUsedPx, int clockWidthPx, int dpi)
{
    if (leftUsedPx <= 0 || clockWidthPx <= 0)
        return 0;
    return leftUsedPx + clockWidthPx + MulDiv(2, dpi, 96) + MulDiv(15, dpi, 96);
}

static void WinMimAdjustTrayNotifyWindowPos(
    WINDOWPOS& wp, const RECT& rcTrayClient, const RECT& rcCurInTray, bool hasCur, bool horizontal, int dpi, int minRequiredWidth = 0)
{
    (void)dpi;
    if (!horizontal)
        return;
    const int trayW = rcTrayClient.right - rcTrayClient.left;
    if (trayW <= 0)
        return;
    const int curW = hasCur ? (rcCurInTray.right - rcCurInTray.left) : 0;
    const int curX = hasCur ? rcCurInTray.left : 0;
    int effW = (wp.flags & SWP_NOSIZE) ? curW : wp.cx;
    if (effW <= 0)
        return;
    // Idempotently expand TrayNotifyWnd to fit Button+SysPager+Clock+gap+ShowDesktop without double-expanding.
    if (minRequiredWidth > 0 && effW < minRequiredWidth)
    {
        effW = (minRequiredWidth < trayW) ? minRequiredWidth : trayW;
        wp.cx = effW;
        wp.flags &= ~SWP_NOSIZE;
    }
    else if (effW > trayW)
    {
        effW = trayW;
        wp.cx = effW;
        wp.flags &= ~SWP_NOSIZE;
    }
    // Always flush-align TrayNotifyWnd's right edge to trayW so Show Desktop never clips past x=1024.
    const int desiredX = (trayW > effW) ? (trayW - effW) : 0;
    if (!(wp.flags & SWP_NOMOVE) || !hasCur || desiredX != curX)
    {
        wp.x = desiredX;
        wp.flags &= ~SWP_NOMOVE;
    }
}

static void WinMimAdjustThumbnailFlyoutPos(
    WINDOWPOS& wp, const RECT& rcWork, const RECT& rcCur, bool hasCur, int dpi)
{
    const bool noMove = (wp.flags & SWP_NOMOVE) != 0;
    const bool noSize = (wp.flags & SWP_NOSIZE) != 0;
    if ((noMove || noSize) && !hasCur)
        return;

    const int x = noMove ? rcCur.left : wp.x;
    const int y = noMove ? rcCur.top : wp.y;
    const int w = noSize ? (rcCur.right - rcCur.left) : wp.cx;
    const int h = noSize ? (rcCur.bottom - rcCur.top) : wp.cy;
    const int workW = rcWork.right - rcWork.left;
    const int workH = rcWork.bottom - rcWork.top;
    if (w <= 0 || h <= 0 || workW <= 0 || workH <= 0)
        return;
    if (w >= (workW * 3) / 4 || h >= (workH * 2) / 3)
        return;

    const int gap = MulDiv(8, dpi, 96);
    const int edgeTol = MulDiv(4, dpi, 96);
    auto iabs = [](int v) { return v < 0 ? -v : v; };

    int nx = x;
    int ny = y;
    if (iabs((y + h) - rcWork.bottom) <= edgeTol)
        ny = rcWork.bottom - gap - h;
    else if (iabs(y - rcWork.top) <= edgeTol)
        ny = rcWork.top + gap;
    else if (iabs((x + w) - rcWork.right) <= edgeTol)
        nx = rcWork.right - gap - w;
    else if (iabs(x - rcWork.left) <= edgeTol)
        nx = rcWork.left + gap;

    if (nx != x || ny != y)
    {
        wp.x = nx;
        wp.y = ny;
        wp.flags &= ~SWP_NOMOVE;
    }
}

static bool WinMimComputePairedThumbShift(
    const RECT& rcOverlay,
    const RECT& rcThumb,
    const RECT& rcThumbRgnInWnd,
    const RECT& rcMonitor,
    const RECT& rcWork,
    int dpi,
    int& outThumbNewY,
    RECT& outThumbRelCard)
{
    outThumbNewY = rcThumb.top;
    outThumbRelCard = {};
    RECT rcRgnScreen{
        rcThumb.left + rcThumbRgnInWnd.left,
        rcThumb.top + rcThumbRgnInWnd.top,
        rcThumb.left + rcThumbRgnInWnd.right,
        rcThumb.top + rcThumbRgnInWnd.bottom
    };
    if (!WinMimIsEligibleThumbnailBlurRect(rcOverlay, rcMonitor)
        || !WinMimIsEligibleThumbnailBlurRect(rcRgnScreen, rcMonitor))
        return false;

    const int edgeTol = MulDiv(4, dpi, 96);
    auto iabs = [](int v) { return v < 0 ? -v : v; };
    int dy = 0;
    if (iabs(rcRgnScreen.bottom - rcWork.bottom) <= edgeTol && rcOverlay.bottom < rcRgnScreen.bottom)
        dy = rcOverlay.bottom - rcRgnScreen.bottom;
    else if (iabs(rcRgnScreen.top - rcWork.top) <= edgeTol && rcOverlay.top > rcRgnScreen.top)
        dy = rcOverlay.top - rcRgnScreen.top;

    outThumbNewY = rcThumb.top + dy;
    outThumbRelCard = {
        rcOverlay.left - rcThumb.left,
        rcOverlay.top - outThumbNewY,
        rcOverlay.right - rcThumb.left,
        rcOverlay.bottom - outThumbNewY
    };
    return true;
}

static void WinMimComputePreviewRimBounds(
    const RECT& rcOverlay,
    int dpi,
    RECT& outCardRect,
    RECT& outWindowRect,
    int& outPadX,
    int& outPadTop,
    int& outPadBottom)
{
    const int expandL = MulDiv(3, dpi, 96);
    const int expandR = MulDiv(1, dpi, 96);
    const int expandT = MulDiv(4, dpi, 96);
    const int expandB = 0;
    outPadX = MulDiv(13, dpi, 96);
    outPadTop = MulDiv(12, dpi, 96);
    outPadBottom = MulDiv(8, dpi, 96);

    outCardRect = {
        rcOverlay.left - expandL,
        rcOverlay.top - expandT,
        rcOverlay.right + expandR,
        rcOverlay.bottom + expandB
    };
    outWindowRect = {
        outCardRect.left - outPadX,
        outCardRect.top - outPadTop,
        outCardRect.right + outPadX,
        outCardRect.bottom + outPadBottom
    };
}

static bool WinMimAdjustJumpListPos(
    WINDOWPOS& wp, const RECT& rcWork, const RECT& rcCur, bool hasCur, int dpi)
{
    const bool noMove = (wp.flags & SWP_NOMOVE) != 0;
    const bool noSize = (wp.flags & SWP_NOSIZE) != 0;
    if ((noMove || noSize) && !hasCur)
        return false;

    const int x = noMove ? rcCur.left : wp.x;
    const int y = noMove ? rcCur.top : wp.y;
    const int w = noSize ? (rcCur.right - rcCur.left) : wp.cx;
    const int h = noSize ? (rcCur.bottom - rcCur.top) : wp.cy;

    const int minW = MulDiv(160, dpi, 96);
    const int maxW = MulDiv(460, dpi, 96);
    const int minH = MulDiv(48, dpi, 96);
    const int maxH = MulDiv(560, dpi, 96);
    if (w < minW || w > maxW || h < minH || h > maxH)
        return false;

    const int gap = MulDiv(8, dpi, 96);
    const int edgeTol = MulDiv(4, dpi, 96);
    auto iabs = [](int v) { return v < 0 ? -v : v; };
    if (iabs((y + h) - rcWork.bottom) > edgeTol)
        return false;

    const int ny = rcWork.bottom - gap - h;
    if (ny == y)
        return false;
    wp.x = x;
    wp.y = ny;
    wp.flags &= ~SWP_NOMOVE;
    return true;
}

static void WinMimRenderAeroPreviewRimPixels(
    DWORD* pixels,
    int w,
    int h,
    int padX,
    int padTop,
    int padBottom,
    int dpi,
    int expandL = 0,
    int expandR = 0,
    int expandT = 0)
{
    if (!pixels || w <= 0 || h <= 0)
        return;
    const size_t total = static_cast<size_t>(w) * static_cast<size_t>(h);
    for (size_t i = 0; i < total; ++i)
        pixels[i] = 0;

    const int cardX0 = padX;
    const int cardY0 = padTop;
    const int cardX1 = w - padX;
    const int cardY1 = h - padBottom;
    const int cardW = cardX1 - cardX0;
    const int cardH = cardY1 - cardY0;
    if (cardW < 16 || cardH < 16)
        return;

    const int overlayX0 = padX + expandL;
    const int overlayY0 = padTop + expandT;
    const int overlayX1 = w - padX - expandR;
    const int overlayY1 = cardY1;
    const int overlayW = overlayX1 - overlayX0;

    const bool singleThumb = overlayW > 0 && overlayW <= MulDiv(280, dpi, 96);
    const int cutL = singleThumb ? (overlayX0 + MulDiv(14, dpi, 96)) : (overlayX0 + MulDiv(12, dpi, 96));
    const int cutT = overlayY0 + MulDiv(36, dpi, 96);
    const int cutR = singleThumb ? (overlayX1 - MulDiv(17, dpi, 96)) : (overlayX1 - MulDiv(12, dpi, 96));
    const int cutB = singleThumb ? (overlayY1 - MulDiv(19, dpi, 96)) : (overlayY1 - MulDiv(16, dpi, 96));

    const int radius = MulDiv(6, dpi, 96);
    const float r = static_cast<float>(radius > 1 ? radius : 1);
    const float hx = static_cast<float>(cardW) * 0.5f;
    const float hy = static_cast<float>(cardH) * 0.5f;
    const float cx = static_cast<float>(cardX0) + hx;
    const float cy = static_cast<float>(cardY0) + hy;
    const float maxSideShadow = static_cast<float>(padX > padTop ? padX : padTop) + 0.5f;
    const float shadowOffY = static_cast<float>(MulDiv(2, dpi, 96));

    auto packPremul = [](BYTE red, BYTE grn, BYTE blu, BYTE alpha) -> DWORD {
        const BYTE pr = static_cast<BYTE>((red * alpha + 127) / 255);
        const BYTE pg = static_cast<BYTE>((grn * alpha + 127) / 255);
        const BYTE pb = static_cast<BYTE>((blu * alpha + 127) / 255);
        return (static_cast<DWORD>(alpha) << 24)
            | (static_cast<DWORD>(pr) << 16)
            | (static_cast<DWORD>(pg) << 8)
            | static_cast<DWORD>(pb);
    };

    auto lerpB = [](int a, int b, float t) -> BYTE {
        if (t <= 0.0f) return static_cast<BYTE>(a);
        if (t >= 1.0f) return static_cast<BYTE>(b);
        return static_cast<BYTE>(a + static_cast<int>((b - a) * t + 0.5f));
    };

    for (int y = 0; y < h; ++y)
    {
        if (padBottom == 0 && y >= cardY1)
            continue;
        for (int x = 0; x < w; ++x)
        {
            const float dx = std::fabs((static_cast<float>(x) + 0.5f) - cx) - (hx - r);
            const float dy = std::fabs((static_cast<float>(y) + 0.5f) - cy) - (hy - r);
            const float ox = dx > 0.0f ? dx : 0.0f;
            const float oy = dy > 0.0f ? dy : 0.0f;
            const float m = dx > dy ? dx : dy;
            const float dist = std::sqrt(ox * ox + oy * oy) + (m < 0.0f ? m : 0.0f) - r;

            if (dist >= 0.0f)
            {
                // Soft downward-biased Win7 Aero drop shadow; bottom 8px gap transitions ~#4E5052 -> #C7CBD0 over #F1F5FB.
                int shA = 0;
                if (y >= cardY1 && padBottom > 0 && x >= cardX0 - padX && x < cardX1 + padX)
                {
                    const float sdx = std::fabs((static_cast<float>(x) + 0.5f) - cx) - (hx - r);
                    const float horiz = sdx > 0.0f ? sdx : 0.0f;
                    const float bt = (static_cast<float>(y - cardY1) + 0.5f) / static_cast<float>(padBottom);
                    const float ht = (padX > 0) ? (horiz / static_cast<float>(padX)) : 1.0f;
                    const float baseA = 176.0f * (1.0f - bt) + 42.0f * bt;
                    const float hFalloff = (ht < 1.0f) ? ((1.0f - ht) * (1.0f - ht)) : 0.0f;
                    shA = static_cast<int>(baseA * (horiz <= 0.5f ? 1.0f : hFalloff) + 0.5f);
                }
                else
                {
                    const float sdy = std::fabs((static_cast<float>(y) + 0.5f) - (cy + shadowOffY)) - (hy - r);
                    const float soy = sdy > 0.0f ? sdy : 0.0f;
                    const float sm = dx > sdy ? dx : sdy;
                    const float sDist = std::sqrt(ox * ox + soy * soy) + (sm < 0.0f ? sm : 0.0f) - r;
                    const float useDist = sDist > 0.0f ? sDist : dist;
                    if (maxSideShadow > 0.5f && useDist < maxSideShadow)
                    {
                        const float t = useDist / maxSideShadow;
                        shA = static_cast<int>(108.0f * (1.0f - t) * (1.0f - t) + 0.5f);
                    }
                }
                if (shA > 0)
                    pixels[y * w + x] = static_cast<DWORD>(shA > 255 ? 255 : shA) << 24;
            }
            else if (dist >= -1.0f)
            {
                // Crisp Win7 Aero outer perimeter (composited ~#495664 over bright desktop).
                pixels[y * w + x] = packPremul(0x3D, 0x4A, 0x58, 242);
            }
            else if (dist >= -2.0f)
            {
                // Bright Win7 Aero 1px inner bevel (composited ~#D3E8FD / #C6E0FA).
                if (y >= cardY1 - 4)
                    pixels[y * w + x] = packPremul(0xC4, 0xDE, 0xF8, 218);
                else
                    pixels[y * w + x] = packPremul(0xD1, 0xE6, 0xFC, 230);
            }
            else if (x >= cutL && x < cutR && y >= cutT && y < cutB)
            {
                // Live thumbnail cutout stays strictly 0x00000000 (100% sharp).
                pixels[y * w + x] = 0;
            }
            else if (singleThumb && x >= cutL - 1 && x <= cutR && y >= cutT - 1 && y <= cutB)
            {
                // Crisp 1px dark Aero thumbnail inner border.
                pixels[y * w + x] = packPremul(0x4E, 0x60, 0x72, 220);
            }
            else if (x < overlayX0 || x >= overlayX1 || y < overlayY0)
            {
                // Expanded outer card frame ring outside rcOverlay (#829AB3 -> #A9CCEE).
                const float vt = (cardH > 1) ? static_cast<float>(y - cardY0) / static_cast<float>(cardH - 1) : 0.0f;
                pixels[y * w + x] = packPremul(
                    lerpB(0x82, 0xA9, vt),
                    lerpB(0x9A, 0xCC, vt),
                    lerpB(0xB3, 0xEE, vt),
                    230);
            }
            else if (y < cutT - 1)
            {
                // Continuous uniform sky-blue Aero glass header (~#829AB3 over #39454F) with zero title-box seam.
                pixels[y * w + x] = packPremul(186, 221, 255, 140);
            }
            else
            {
                // Left/right/bottom sky-blue Aero glass frame margins (#37434D -> ~#A9CCEE at bottom).
                const float vt = (cardH > 1) ? static_cast<float>(y - cardY0) / static_cast<float>(cardH - 1) : 0.0f;
                pixels[y * w + x] = packPremul(
                    lerpB(184, 180, vt),
                    lerpB(220, 221, vt),
                    lerpB(252, 253, vt),
                    lerpB(194, 224, vt));
            }
        }
    }
}

static void WinMimComputeJumpListLayout(
    const RECT& rcBtnScreen,
    const RECT& rcWork,
    int itemCount,
    int dpi,
    RECT& outCardRect,
    RECT& outWindowRect,
    int& outPadX,
    int& outPadTop,
    int& outPadBottom)
{
    if (itemCount < 1)
        itemCount = 1;
    const int cardW = MulDiv(298, dpi, 96);
    const int cardH = MulDiv(24 + itemCount * 22 + (itemCount > 1 ? (itemCount - 1) : 0), dpi, 96);
    const int gap = MulDiv(8, dpi, 96);
    const int sideMargin = MulDiv(4, dpi, 96);

    const int btnCenterX = (rcBtnScreen.left + rcBtnScreen.right + 1) / 2;
    int cardX = btnCenterX - cardW / 2;
    if (cardX < rcWork.left + sideMargin)
        cardX = rcWork.left + sideMargin;
    if (cardX + cardW > rcWork.right - sideMargin)
        cardX = rcWork.right - sideMargin - cardW;

    const int cardBottom = rcWork.bottom - gap;
    const int cardTop = cardBottom - cardH;

    outPadX = MulDiv(10, dpi, 96);
    outPadTop = MulDiv(8, dpi, 96);
    outPadBottom = MulDiv(8, dpi, 96);
    outCardRect = { cardX, cardTop, cardX + cardW, cardBottom };
    outWindowRect = {
        outCardRect.left - outPadX,
        outCardRect.top - outPadTop,
        outCardRect.right + outPadX,
        outCardRect.bottom + outPadBottom
    };
}

static void WinMimComputeJumpListRowRect(
    int cardX0, int cardY0, int cardW, int rowIndex, int dpi, RECT& outRowRect, int& outIconCenterX, int& outTextLeftX)
{
    const int frame = MulDiv(6, dpi, 96);
    const int topInset = MulDiv(6, dpi, 96);
    const int rowH = MulDiv(22, dpi, 96);
    const int y0 = cardY0 + frame + topInset + rowIndex * rowH + (rowIndex > 0 ? 1 : 0);
    outRowRect = { cardX0 + frame + MulDiv(4, dpi, 96), y0, cardX0 + cardW - frame - MulDiv(4, dpi, 96), y0 + rowH };
    outIconCenterX = cardX0 + MulDiv(25, dpi, 96);
    outTextLeftX = cardX0 + MulDiv(39, dpi, 96);
}

static void WinMimRenderAeroOverflowRimPixels(
    DWORD* pixels,
    int w,
    int h,
    int padX,
    int padTop,
    int padBottom,
    int framePx,
    int dpi)
{
    if (!pixels || w <= 0 || h <= 0)
        return;
    const size_t total = static_cast<size_t>(w) * static_cast<size_t>(h);
    for (size_t i = 0; i < total; ++i)
        pixels[i] = 0;

    const int cardX0 = padX;
    const int cardY0 = padTop;
    const int cardX1 = w - padX;
    const int cardY1 = h - padBottom;
    const int cardW = cardX1 - cardX0;
    const int cardH = cardY1 - cardY0;
    if (cardW < framePx * 2 + 8 || cardH < framePx * 2 + 8)
        return;

    const int innerX0 = cardX0 + framePx;
    const int innerY0 = cardY0 + framePx;
    const int innerX1 = cardX1 - framePx;
    const int innerY1 = cardY1 - framePx;

    const int radius = MulDiv(6, dpi, 96);
    const float r = static_cast<float>(radius > 1 ? radius : 1);
    const float hx = static_cast<float>(cardW) * 0.5f;
    const float hy = static_cast<float>(cardH) * 0.5f;
    const float cx = static_cast<float>(cardX0) + hx;
    const float cy = static_cast<float>(cardY0) + hy;
    const float maxSideShadow = static_cast<float>(padX > padTop ? padX : padTop) + 0.5f;
    const float shadowOffY = static_cast<float>(MulDiv(2, dpi, 96));

    auto packPremul = [](BYTE red, BYTE grn, BYTE blu, BYTE alpha) -> DWORD {
        const BYTE pr = static_cast<BYTE>((red * alpha + 127) / 255);
        const BYTE pg = static_cast<BYTE>((grn * alpha + 127) / 255);
        const BYTE pb = static_cast<BYTE>((blu * alpha + 127) / 255);
        return (static_cast<DWORD>(alpha) << 24)
            | (static_cast<DWORD>(pr) << 16)
            | (static_cast<DWORD>(pg) << 8)
            | static_cast<DWORD>(pb);
    };

    for (int y = 0; y < h; ++y)
    {
        for (int x = 0; x < w; ++x)
        {
            if (x >= innerX0 && x < innerX1 && y >= innerY0 && y < innerY1)
            {
                // Keep popup client interior 100% transparent & crisp.
                pixels[y * w + x] = 0;
                continue;
            }
            const float dx = std::fabs((static_cast<float>(x) + 0.5f) - cx) - (hx - r);
            const float dy = std::fabs((static_cast<float>(y) + 0.5f) - cy) - (hy - r);
            const float ox = dx > 0.0f ? dx : 0.0f;
            const float oy = dy > 0.0f ? dy : 0.0f;
            const float m = dx > dy ? dx : dy;
            const float dist = std::sqrt(ox * ox + oy * oy) + (m < 0.0f ? m : 0.0f) - r;

            if (dist >= 0.0f)
            {
                int shA = 0;
                if (y >= cardY1 && padBottom > 0 && x >= cardX0 - padX && x < cardX1 + padX)
                {
                    const float sdx = std::fabs((static_cast<float>(x) + 0.5f) - cx) - (hx - r);
                    const float horiz = sdx > 0.0f ? sdx : 0.0f;
                    const float bt = (static_cast<float>(y - cardY1) + 0.5f) / static_cast<float>(padBottom);
                    const float ht = (padX > 0) ? (horiz / static_cast<float>(padX)) : 1.0f;
                    const float baseA = 160.0f * (1.0f - bt) + 34.0f * bt;
                    const float hFalloff = (ht < 1.0f) ? ((1.0f - ht) * (1.0f - ht)) : 0.0f;
                    shA = static_cast<int>(baseA * (horiz <= 0.5f ? 1.0f : hFalloff) + 0.5f);
                }
                else
                {
                    const float sdy = std::fabs((static_cast<float>(y) + 0.5f) - (cy + shadowOffY)) - (hy - r);
                    const float soy = sdy > 0.0f ? sdy : 0.0f;
                    const float sm = dx > sdy ? dx : sdy;
                    const float sDist = std::sqrt(ox * ox + soy * soy) + (sm < 0.0f ? sm : 0.0f) - r;
                    const float useDist = sDist > 0.0f ? sDist : dist;
                    if (maxSideShadow > 0.5f && useDist < maxSideShadow)
                    {
                        const float t = useDist / maxSideShadow;
                        shA = static_cast<int>(96.0f * (1.0f - t) * (1.0f - t) + 0.5f);
                    }
                }
                if (shA > 0)
                    pixels[y * w + x] = static_cast<DWORD>(shA > 255 ? 255 : shA) << 24;
            }
            else if (dist >= -1.0f)
            {
                // Single crisp Aero outer border (#495664).
                pixels[y * w + x] = packPremul(0x49, 0x56, 0x64, 232);
            }
            else if (dist >= -2.0f)
            {
                // Bright 1px Aero inner bevel (#E2F1FE).
                pixels[y * w + x] = packPremul(0xE2, 0xF1, 0xFE, 235);
            }
            else if (x == innerX0 - 1 || x == innerX1 || y == innerY0 - 1 || y == innerY1)
            {
                // Subtle inner client seam (#5A728A).
                pixels[y * w + x] = packPremul(0x5A, 0x72, 0x8A, 230);
            }
            else
            {
                // Translucent sky-blue Aero glass border ring.
                pixels[y * w + x] = packPremul(190, 224, 252, 205);
            }
        }
    }
}

static void WinMimRenderAeroJumpListBackgroundPixels(
    DWORD* pixels,
    int w,
    int h,
    int padX,
    int padTop,
    int padBottom,
    int dpi,
    int hoveredRow,
    int itemCount)
{
    if (!pixels || w <= 0 || h <= 0)
        return;
    const size_t total = static_cast<size_t>(w) * static_cast<size_t>(h);
    for (size_t i = 0; i < total; ++i)
        pixels[i] = 0;

    const int cardX0 = padX;
    const int cardY0 = padTop;
    const int cardX1 = w - padX;
    const int cardY1 = h - padBottom;
    const int cardW = cardX1 - cardX0;
    const int cardH = cardY1 - cardY0;
    if (cardW < 24 || cardH < 24)
        return;

    const int frame = MulDiv(6, dpi, 96);
    const int innerX0 = cardX0 + frame;
    const int innerY0 = cardY0 + frame;
    const int innerX1 = cardX1 - frame;
    const int innerY1 = cardY1 - frame;
    const int innerH = innerY1 - innerY0;

    const int radius = MulDiv(5, dpi, 96);
    const float r = static_cast<float>(radius > 1 ? radius : 1);
    const float hx = static_cast<float>(cardW) * 0.5f;
    const float hy = static_cast<float>(cardH) * 0.5f;
    const float cx = static_cast<float>(cardX0) + hx;
    const float cy = static_cast<float>(cardY0) + hy;
    const float maxSideShadow = static_cast<float>(padX > padTop ? padX : padTop) + 0.5f;
    const float shadowOffY = static_cast<float>(MulDiv(2, dpi, 96));

    auto packPremul = [](BYTE red, BYTE grn, BYTE blu, BYTE alpha) -> DWORD {
        const BYTE pr = static_cast<BYTE>((red * alpha + 127) / 255);
        const BYTE pg = static_cast<BYTE>((grn * alpha + 127) / 255);
        const BYTE pb = static_cast<BYTE>((blu * alpha + 127) / 255);
        return (static_cast<DWORD>(alpha) << 24)
            | (static_cast<DWORD>(pr) << 16)
            | (static_cast<DWORD>(pg) << 8)
            | static_cast<DWORD>(pb);
    };

    for (int y = 0; y < h; ++y)
    {
        for (int x = 0; x < w; ++x)
        {
            const float dx = std::fabs((static_cast<float>(x) + 0.5f) - cx) - (hx - r);
            const float dy = std::fabs((static_cast<float>(y) + 0.5f) - cy) - (hy - r);
            const float ox = dx > 0.0f ? dx : 0.0f;
            const float oy = dy > 0.0f ? dy : 0.0f;
            const float m = dx > dy ? dx : dy;
            const float dist = std::sqrt(ox * ox + oy * oy) + (m < 0.0f ? m : 0.0f) - r;

            if (dist >= 0.0f)
            {
                int shA = 0;
                if (y >= cardY1 && padBottom > 0 && x >= cardX0 - padX && x < cardX1 + padX)
                {
                    const float sdx = std::fabs((static_cast<float>(x) + 0.5f) - cx) - (hx - r);
                    const float horiz = sdx > 0.0f ? sdx : 0.0f;
                    const float bt = (static_cast<float>(y - cardY1) + 0.5f) / static_cast<float>(padBottom);
                    const float ht = (padX > 0) ? (horiz / static_cast<float>(padX)) : 1.0f;
                    const float baseA = 160.0f * (1.0f - bt) + 34.0f * bt;
                    const float hFalloff = (ht < 1.0f) ? ((1.0f - ht) * (1.0f - ht)) : 0.0f;
                    shA = static_cast<int>(baseA * (horiz <= 0.5f ? 1.0f : hFalloff) + 0.5f);
                }
                else
                {
                    const float sdy = std::fabs((static_cast<float>(y) + 0.5f) - (cy + shadowOffY)) - (hy - r);
                    const float soy = sdy > 0.0f ? sdy : 0.0f;
                    const float sm = dx > sdy ? dx : sdy;
                    const float sDist = std::sqrt(ox * ox + soy * soy) + (sm < 0.0f ? sm : 0.0f) - r;
                    const float useDist = sDist > 0.0f ? sDist : dist;
                    if (maxSideShadow > 0.5f && useDist < maxSideShadow)
                    {
                        const float t = useDist / maxSideShadow;
                        shA = static_cast<int>(92.0f * (1.0f - t) * (1.0f - t) + 0.5f);
                    }
                }
                if (shA > 0)
                    pixels[y * w + x] = static_cast<DWORD>(shA > 255 ? 255 : shA) << 24;
            }
            else if (dist >= -1.0f)
            {
                pixels[y * w + x] = packPremul(0x49, 0x56, 0x64, 232);
            }
            else if (dist >= -2.0f)
            {
                pixels[y * w + x] = packPremul(0xD3, 0xE8, 0xFD, 232);
            }
            else if (x >= innerX0 && x < innerX1 && y >= innerY0 && y < innerY1)
            {
                // Authentic Windows 7 Jump List opaque light background bands:
                // top (#F1F5FB), middle (#FEFEFF), bottom (#F0F5FB).
                const int iy = y - innerY0;
                const int topBandEnd = MulDiv(10, dpi, 96);
                const int botBandStart = innerH - MulDiv(12, dpi, 96);
                if (iy < topBandEnd)
                    pixels[y * w + x] = packPremul(0xF1, 0xF5, 0xFB, 255);
                else if (iy >= botBandStart)
                    pixels[y * w + x] = packPremul(0xF0, 0xF5, 0xFB, 255);
                else
                    pixels[y * w + x] = packPremul(0xFE, 0xFE, 0xFF, 255);
            }
            else if (x == innerX0 - 1 || x == innerX1 || y == innerY0 - 1 || y == innerY1)
            {
                pixels[y * w + x] = packPremul(0x8A, 0xA6, 0xC1, 240);
            }
            else
            {
                // Sky-blue Aero glass border around Jump List panel.
                pixels[y * w + x] = packPremul(192, 224, 250, 212);
            }
        }
    }

    if (hoveredRow >= 0 && hoveredRow < itemCount)
    {
        RECT rcRow{};
        int iconCx = 0, textLx = 0;
        WinMimComputeJumpListRowRect(cardX0, cardY0, cardW, hoveredRow, dpi, rcRow, iconCx, textLx);
        for (int y = rcRow.top; y < rcRow.bottom; ++y)
        {
            for (int x = rcRow.left; x < rcRow.right; ++x)
            {
                if (x < innerX0 || x >= innerX1 || y < innerY0 || y >= innerY1)
                    continue;
                const bool corner = (x == rcRow.left || x == rcRow.right - 1) && (y == rcRow.top || y == rcRow.bottom - 1);
                if (corner)
                    continue;
                const bool border = (x == rcRow.left || x == rcRow.right - 1 || y == rcRow.top || y == rcRow.bottom - 1);
                if (border)
                    pixels[y * w + x] = packPremul(0x88, 0xB8, 0xE8, 255);
                else
                    pixels[y * w + x] = packPremul(0xD8, 0xE8, 0xFA, 255);
            }
        }
    }
}

static bool WinMimComputeScaledIconTarget(
    int requestedW, int requestedH, int dpi, bool largeIcons,
    int& outXShift, int& outYShift, int& outW, int& outH)
{
    outXShift = 0;
    outYShift = 0;
    outW = requestedW;
    outH = requestedH;
    const int diff = (requestedW > requestedH) ? (requestedW - requestedH) : (requestedH - requestedW);
    if (!largeIcons || requestedW <= 0 || requestedH <= 0 || diff > 2)
        return false;
    const int minMatch = MulDiv(20, dpi, 96);
    const int maxMatch = MulDiv(28, dpi, 96);
    const int target = MulDiv(32, dpi, 96);
    const int maxSide = (requestedW > requestedH) ? requestedW : requestedH;
    const int minSide = (requestedW < requestedH) ? requestedW : requestedH;
    if (minSide < minMatch || maxSide > maxMatch || maxSide >= target)
        return false;
    outXShift = -(target - requestedW) / 2;
    outYShift = -(target - requestedH) / 2;
    outW = target;
    outH = target;
    return true;
}

static void WinMimAdjustShowDesktopWindowPos(
    WINDOWPOS& wp, const RECT& rcParent, const RECT& rcCurrentInParent, bool hasCurrent, bool horizontal, int dpi)
{
    const int parentW = rcParent.right - rcParent.left;
    const int parentH = rcParent.bottom - rcParent.top;
    if (parentW <= 0 || parentH <= 0)
        return;

    const int targetExtent = MulDiv(15, dpi, 96);
    const int curX = hasCurrent ? rcCurrentInParent.left : 0;
    const int curY = hasCurrent ? rcCurrentInParent.top : 0;
    const int curW = hasCurrent ? (rcCurrentInParent.right - rcCurrentInParent.left) : 0;
    const int curH = hasCurrent ? (rcCurrentInParent.bottom - rcCurrentInParent.top) : 0;

    const bool noMove = (wp.flags & SWP_NOMOVE) != 0;
    const bool noSize = (wp.flags & SWP_NOSIZE) != 0;
    const int effX = noMove ? curX : wp.x;
    const int effY = noMove ? curY : wp.y;
    const int effW = noSize ? curW : wp.cx;
    const int effH = noSize ? curH : wp.cy;

    int desiredX = effX;
    int desiredY = effY;
    int desiredW = effW;
    int desiredH = effH;
    if (horizontal)
    {
        desiredW = targetExtent;
        desiredX = (parentW > desiredW) ? (parentW - desiredW) : 0;
        const bool yOutOfBounds = (effY < 0) || (effY >= parentH) || (effH > 0 && effY + effH > parentH);
        const bool staleVertHeight = noSize && (effH <= 0 || effH > parentH || (effH == targetExtent && parentH > targetExtent * 2));
        if ((noMove && yOutOfBounds) || staleVertHeight)
        {
            desiredY = 0;
            desiredH = parentH;
        }
        else
        {
            desiredY = effY;
            desiredH = (effH > 0) ? effH : parentH;
            if (noMove && desiredY + desiredH > parentH)
            {
                desiredY = 0;
                desiredH = parentH;
            }
        }
    }
    else
    {
        desiredH = targetExtent;
        desiredY = (parentH > desiredH) ? (parentH - desiredH) : 0;
        const bool xOutOfBounds = (effX < 0) || (effX >= parentW) || (effW > 0 && effX + effW > parentW);
        const bool staleHorizWidth = noSize && (effW <= 0 || effW > parentW || (effW == targetExtent && parentW > targetExtent * 2));
        if ((noMove && xOutOfBounds) || staleHorizWidth)
        {
            desiredX = 0;
            desiredW = parentW;
        }
        else
        {
            desiredX = effX;
            desiredW = (effW > 0) ? effW : parentW;
            if (noMove && desiredX + desiredW > parentW)
            {
                desiredX = 0;
                desiredW = parentW;
            }
        }
    }

    if (!noMove)
    {
        wp.x = desiredX;
        wp.y = desiredY;
    }
    else if (!hasCurrent || desiredX != effX || desiredY != effY)
    {
        wp.x = desiredX;
        wp.y = desiredY;
        wp.flags &= ~SWP_NOMOVE;
    }

    if (!noSize)
    {
        wp.cx = desiredW;
        wp.cy = desiredH;
    }
    else if (!hasCurrent || desiredW != effW || desiredH != effH)
    {
        wp.cx = desiredW;
        wp.cy = desiredH;
        wp.flags &= ~SWP_NOSIZE;
    }
}

static void WinMimAdjustTrayClockWindowPos(
    WINDOWPOS& wp, const RECT& rcParent, const RECT& rcCurrentInParent, bool hasCurrent, bool horizontal, int dpi, int minLeftPx = 0)
{
    const int parentW = rcParent.right - rcParent.left;
    const int parentH = rcParent.bottom - rcParent.top;
    if (parentW <= 0 || parentH <= 0)
        return;

    const int targetExtent = MulDiv(15, dpi, 96);
    const int gap = MulDiv(2, dpi, 96);
    const bool noMove = (wp.flags & SWP_NOMOVE) != 0;
    const bool noSize = (wp.flags & SWP_NOSIZE) != 0;
    if ((noMove || noSize) && !hasCurrent)
        return;

    const int x = noMove ? rcCurrentInParent.left : wp.x;
    const int y = noMove ? rcCurrentInParent.top : wp.y;
    const int w = noSize ? (rcCurrentInParent.right - rcCurrentInParent.left) : wp.cx;
    const int h = noSize ? (rcCurrentInParent.bottom - rcCurrentInParent.top) : wp.cy;

    int desiredX = x;
    int desiredY = y;
    if (horizontal)
    {
        const int maxRight = parentW - targetExtent - gap;
        if (w > 0 && desiredX + w > maxRight)
            desiredX = (maxRight > w) ? (maxRight - w) : 0;
        if (minLeftPx > 0 && desiredX < minLeftPx && minLeftPx + w <= maxRight)
            desiredX = minLeftPx;
        if (noMove && (desiredX < 0 || desiredX >= parentW))
            desiredX = 0;
        if (noMove && (desiredY < 0 || desiredY >= parentH || (h > 0 && desiredY + h > parentH)))
            desiredY = 0;
    }
    else
    {
        const int maxBottom = parentH - targetExtent - gap;
        if (h > 0 && desiredY + h > maxBottom)
            desiredY = (maxBottom > h) ? (maxBottom - h) : 0;
        if (noMove && (desiredY < 0 || desiredY >= parentH))
            desiredY = 0;
        if (noMove && (desiredX < 0 || desiredX >= parentW || (w > 0 && desiredX + w > parentW)))
            desiredX = 0;
    }

    if (desiredX != x || desiredY != y)
    {
        wp.x = desiredX;
        wp.y = desiredY;
        wp.flags &= ~SWP_NOMOVE;
    }
}

#ifndef WINMIM_GEOMETRY_TEST_ONLY
#include <commctrl.h>
#include <dwmapi.h>
#include <objbase.h>
#include <shellapi.h>
#include <shlobj.h>
#include <uxtheme.h>
#include <windhawk_utils.h>
#include <atomic>
#include <cwctype>
#include <mutex>
#include <string>
#include <unordered_map>
#include <unordered_set>
#include <vector>

// Minimal self-contained TSF declarations verified against Windows SDK 10.0.26100.0 msctf.h.
static const CLSID kClsidTfInputProcessorProfiles =
    { 0x33c53a50, 0xf456, 0x4884, { 0xb0, 0x49, 0x85, 0xfd, 0x64, 0x3e, 0xcf, 0xed } };
static const IID kIidITfInputProcessorProfileMgr =
    { 0x71c6e74c, 0x0f28, 0x11d8, { 0xa8, 0x2a, 0x00, 0x06, 0x5b, 0x84, 0x43, 0x5c } };
static const GUID kGuidNull = { 0, 0, 0, { 0, 0, 0, 0, 0, 0, 0, 0 } };
static constexpr DWORD kTfProfileTypeKeyboardLayout = 0x0002;
static constexpr DWORD kTfIppmfForSession = 0x20000000;
static constexpr DWORD kTfIppmfDontCareCurrentInputLanguage = 0x00000004;

MIDL_INTERFACE("71c6e74c-0f28-11d8-a82a-00065b84435c")
WinMimITfInputProcessorProfileMgr : public IUnknown
{
public:
    virtual HRESULT STDMETHODCALLTYPE ActivateProfile(
        DWORD dwProfileType,
        LANGID langid,
        REFCLSID clsid,
        REFGUID guidProfile,
        HKL hkl,
        DWORD dwFlags) = 0;
};

typedef struct tagBUTTONRENDERINFOSTATES
{
    char data[12];
} BUTTONRENDERINFOSTATES, *PBUTTONRENDERINFOSTATES;

using CTaskBtnGroup__DrawBar_t = void(__cdecl*)(void* pThis, HDC hDC, void* pRenderInfo, PBUTTONRENDERINFOSTATES pRenderStates);
using CTaskBtnGroup_GetGroupType_t = int(__cdecl*)(void* pThis);
using CTaskBtnGroup_GetNumItems_t = int(__cdecl*)(void* pThis);
using CTaskBtnGroup_GetTaskItem_t = void*(__cdecl*)(void* pThis, int index);
using CTaskBtnGroup_GetGroup_t = void*(__cdecl*)(void* pThis);
using CWindowTaskItem_GetWindow_t = HWND(__cdecl*)(void* pThis);
using CTaskGroup_GetShortcutPath_t = LPCWSTR(__cdecl*)(void* pThis);

// Undocumented Win10 IPinnedList3 COM interface for real taskbar pin/unpin.
static const CLSID kClsidTaskbandPin =
    { 0x90AA3A4E, 0x1CBA, 0x4233, { 0xB8, 0xBB, 0x53, 0x57, 0x73, 0xD4, 0x84, 0x49 } };
static const IID kIidIPinnedList3 =
    { 0x0DD79AE2, 0xD156, 0x45D4, { 0x9E, 0xEB, 0x3B, 0x54, 0x97, 0x69, 0xE9, 0x40 } };

enum WinMimPLMC : int
{
    kPlmcExplorer = 4
};

MIDL_INTERFACE("0DD79AE2-D156-45D4-9EEB-3B549769E940")
WinMimIPinnedList3 : public IUnknown
{
public:
    virtual HRESULT STDMETHODCALLTYPE EnumObjects(void**) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetPinnableInfo(void*, int, void**, void**, LPWSTR*, int*) = 0;
    virtual HRESULT STDMETHODCALLTYPE IsPinnable(void*, int) = 0;
    virtual HRESULT STDMETHODCALLTYPE Resolve(HWND, ULONG, PCIDLIST_ABSOLUTE, PIDLIST_ABSOLUTE*) = 0;
    virtual HRESULT STDMETHODCALLTYPE LegacyModify(PCIDLIST_ABSOLUTE, PCIDLIST_ABSOLUTE) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetChangeCount(ULONG*) = 0;
    virtual HRESULT STDMETHODCALLTYPE IsPinned(PCIDLIST_ABSOLUTE) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetPinnedItem(PCIDLIST_ABSOLUTE, PIDLIST_ABSOLUTE*) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetAppIDForPinnedItem(PCIDLIST_ABSOLUTE, LPWSTR*) = 0;
    virtual HRESULT STDMETHODCALLTYPE ItemChangeNotify(PCIDLIST_ABSOLUTE, PCIDLIST_ABSOLUTE) = 0;
    virtual HRESULT STDMETHODCALLTYPE UpdateForRemovedItemsAsNecessary(void) = 0;
    virtual HRESULT STDMETHODCALLTYPE PinShellLink(ULONG, void*) = 0;
    virtual HRESULT STDMETHODCALLTYPE GetPinnedItemForAppID(LPCWSTR, PIDLIST_ABSOLUTE*) = 0;
    virtual HRESULT STDMETHODCALLTYPE Modify(PCIDLIST_ABSOLUTE unpin, PCIDLIST_ABSOLUTE pin, WinMimPLMC caller) = 0;
};
using CreateWindowExW_t = HWND(WINAPI*)(DWORD, LPCWSTR, LPCWSTR, DWORD, int, int, int, int, HWND, HMENU, HINSTANCE, LPVOID);
using OpenThemeData_t = HTHEME(WINAPI*)(HWND, LPCWSTR);
using OpenThemeDataEx_t = HTHEME(WINAPI*)(HWND, LPCWSTR, DWORD);
using OpenThemeDataForDpi_t = HTHEME(WINAPI*)(HWND, LPCWSTR, UINT);
using CloseThemeData_t = HRESULT(WINAPI*)(HTHEME);
using DrawThemeBackground_t = HRESULT(WINAPI*)(HTHEME, HDC, int, int, LPCRECT, LPCRECT);
using DrawThemeBackgroundEx_t = HRESULT(WINAPI*)(HTHEME, HDC, int, int, LPCRECT, const DTBGOPTS*);
using DrawThemeTextEx_t = HRESULT(WINAPI*)(HTHEME, HDC, int, int, LPCWSTR, int, DWORD, LPRECT, const DTTOPTS*);
using GetThemeMargins_t = HRESULT(WINAPI*)(HTHEME, HDC, int, int, int, LPCRECT, MARGINS*);
using GetThemePartSize_t = HRESULT(WINAPI*)(HTHEME, HDC, int, int, LPCRECT, THEMESIZE, SIZE*);
using ImageList_DrawIndirect_t = BOOL(WINAPI*)(IMAGELISTDRAWPARAMS*);
using DrawIconEx_t = BOOL(WINAPI*)(HDC, int, int, HICON, int, int, UINT, HBRUSH, UINT);
using EndPaint_t = BOOL(WINAPI*)(HWND, const PAINTSTRUCT*);
using GdiAlphaBlend_t = BOOL(WINAPI*)(HDC, int, int, int, int, HDC, int, int, int, int, BLENDFUNCTION);
using AlphaBlendFn_t = BOOL(WINAPI*)(HDC, int, int, int, int, HDC, int, int, int, int, BLENDFUNCTION);

static constexpr int kTmtContentMargins = 3602;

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
static constexpr int ACCENT_ENABLE_GRADIENT = 1;
static constexpr int ACCENT_ENABLE_TRANSPARENTGRADIENT = 2;
static constexpr int ACCENT_ENABLE_BLURBEHIND = 3;
static constexpr int ACCENT_ENABLE_ACRYLICBLURBEHIND = 4;
static constexpr DWORD DWMWA_USE_IMMERSIVE_DARK_MODE_VAL = 20;

static SetWindowCompositionAttribute_t SetWindowCompositionAttribute_orig = nullptr;
static AllowDarkModeForWindow_t AllowDarkModeForWindow_fn = nullptr;

static CTaskBtnGroup__DrawBar_t CTaskBtnGroup__DrawBar_orig = nullptr;
static CTaskBtnGroup_GetGroupType_t CTaskBtnGroup_GetGroupType_orig = nullptr;
static CTaskBtnGroup_GetNumItems_t CTaskBtnGroup_GetNumItems_orig = nullptr;
static CTaskBtnGroup_GetTaskItem_t CTaskBtnGroup_GetTaskItem_orig = nullptr;
static CTaskBtnGroup_GetGroup_t CTaskBtnGroup_GetGroup_orig = nullptr;
static CWindowTaskItem_GetWindow_t CWindowTaskItem_GetWindow_orig = nullptr;
static CTaskGroup_GetShortcutPath_t CTaskGroup_GetShortcutPath_orig = nullptr;
static CreateWindowExW_t CreateWindowExW_orig = nullptr;
using CreateWindowInBand_t = HWND(WINAPI*)(DWORD, LPCWSTR, LPCWSTR, DWORD, int, int, int, int, HWND, HMENU, HINSTANCE, LPVOID, DWORD);
using CreateWindowInBandEx_t = HWND(WINAPI*)(DWORD, LPCWSTR, LPCWSTR, DWORD, int, int, int, int, HWND, HMENU, HINSTANCE, LPVOID, DWORD, DWORD);
static CreateWindowInBand_t CreateWindowInBand_orig = nullptr;
static CreateWindowInBandEx_t CreateWindowInBandEx_orig = nullptr;
static OpenThemeData_t OpenThemeData_orig = nullptr;
static OpenThemeDataEx_t OpenThemeDataEx_orig = nullptr;
static OpenThemeDataForDpi_t OpenThemeDataForDpi_orig = nullptr;
static CloseThemeData_t CloseThemeData_orig = nullptr;
static DrawThemeBackground_t DrawThemeBackground_orig = nullptr;
static DrawThemeBackgroundEx_t DrawThemeBackgroundEx_orig = nullptr;
static DrawThemeTextEx_t DrawThemeTextEx_orig = nullptr;
static GetThemeMargins_t GetThemeMargins_orig = nullptr;
static GetThemePartSize_t GetThemePartSize_orig = nullptr;
static ImageList_DrawIndirect_t ImageList_DrawIndirect_orig = nullptr;
static DrawIconEx_t DrawIconEx_orig = nullptr;
static EndPaint_t EndPaint_orig = nullptr;
static GdiAlphaBlend_t GdiAlphaBlend_orig = nullptr;
static AlphaBlendFn_t g_alphaBlendFn = nullptr;
static HANDLE g_stopDeferredEvent = nullptr;
static HANDLE g_deferredThread = nullptr;

static std::atomic<bool> g_unloading{false};
static std::atomic<int> g_scaledIconLogs{0};
static std::atomic<int> g_langBarLogs{0};
static std::atomic<bool> g_overflowVisible{false};
static HWINEVENTHOOK g_overlayEventHook = nullptr;
static DWORD g_overlayEventHookTid = 0;
static thread_local bool tl_inOverlayEvent = false;
static constexpr UINT kWinMimDeferredRefreshMsg = WM_APP + 0x371;
static constexpr UINT kWinMimDestroyLangBarMsg = WM_APP + 0x372;
static constexpr UINT kWinMimOverlaySyncMsg = WM_APP + 0x373;
static constexpr UINT kWinMimCleanupOverlayHookMsg = WM_APP + 0x374;
static constexpr UINT kWinMimDestroyPreviewRimMsg = WM_APP + 0x375;
static constexpr UINT kWinMimDestroyJumpListMsg = WM_APP + 0x376;
static constexpr UINT kWinMimDestroyOverflowRimMsg = WM_APP + 0x377;
static std::wstring g_uiLanguage;
static bool g_overflowLinkHovered = false;
static bool g_overflowLinkPressed = false;

static std::mutex g_stateMutex;
static std::unordered_set<HWND> g_subclassedTaskLists;
static std::unordered_map<HWND, HTHEME> g_taskListThemes;
struct OverlayRegionState
{
    bool origRegionSaved = false;
    bool regionApplied = false;
    bool hadOrigRegion = false;
    int lastW = 0;
    int lastH = 0;
    RECT lastCard{};
    int lastLoggedW = 0;
    int lastLoggedH = 0;
    HRGN origRegion = nullptr;
};
static std::unordered_map<HWND, OverlayRegionState> g_overlayRegions;
static std::unordered_map<HWND, HWND> g_langBarWindows;
static bool g_langBarClassRegistered = false;
static constexpr const wchar_t* kLangBarClassName = L"WinMimSevenLangBar";
static constexpr UINT_PTR kLangBarTimerId = 0x574D4C42;
static HWND g_previewRimWnd = nullptr;
static HWND g_previewRimOwnerOverlay = nullptr;
static bool g_previewRimClassRegistered = false;
static constexpr const wchar_t* kPreviewRimClassName = L"WinMimSevenPreviewRim";
static constexpr UINT_PTR kPreviewRimTimerId = 0x574D5052;
static HWND g_overflowRimWnd = nullptr;
static HWND g_overflowRimOwner = nullptr;
static bool g_overflowRimClassRegistered = false;
static constexpr const wchar_t* kOverflowRimClassName = L"WinMimSevenOverflowRim";
static constexpr UINT_PTR kOverflowRimTimerId = 0x574D4F52;
struct TaskButtonHit
{
    RECT rcBtn{};
    void* group = nullptr;
    bool isPinned = false;
    int numItems = 0;
    bool isActive = false;
};
struct JumpListState
{
    std::wstring exePath;
    std::wstring shortcutPath;
    std::wstring appName;
    std::vector<HWND> windows;
    HICON appIcon = nullptr;
    bool isPinned = false;
    int dpi = 96;
    int padX = 10;
    int padTop = 8;
    int padBottom = 8;
    int cardW = 298;
    int cardH = 92;
    int hoveredRow = -1;
    int itemCount = 3;
};
static std::unordered_map<HWND, std::vector<TaskButtonHit>> g_taskButtonHits;
static HWND g_jumpListWnd = nullptr;
static bool g_jumpListClassRegistered = false;
static constexpr const wchar_t* kJumpListClassName = L"WinMimSevenJumpList";
static JumpListState g_jumpState;
static ULONGLONG g_absorbContextMenuUntil = 0;
static HWND g_lastNonTrayFg = nullptr;
static HWND g_lastNonTrayFocus = nullptr;
static bool g_langBarHovered = false;
static std::unordered_set<HTHEME> g_extendedUiThemes;
static std::unordered_set<HTHEME> g_taskBandThemes;
static std::unordered_set<HTHEME> g_overflowFlyoutThemes;
using RegGetValueW_t = LSTATUS(WINAPI*)(HKEY, LPCWSTR, LPCWSTR, DWORD, LPDWORD, PVOID, LPDWORD);
using RegQueryValueExW_t = LSTATUS(WINAPI*)(HKEY, LPCWSTR, LPDWORD, LPDWORD, LPBYTE, LPDWORD);
using ShouldSystemUseDarkMode_t = BOOL(WINAPI*)();
static RegGetValueW_t RegGetValueW_orig = nullptr;
static RegQueryValueExW_t RegQueryValueExW_orig = nullptr;
static ShouldSystemUseDarkMode_t ShouldSystemUseDarkMode_orig = nullptr;
static std::unordered_set<HWND> g_subclassedPopups;
static std::unordered_set<HWND> g_subclassedChevrons;
static std::unordered_set<HWND> g_subclassedThumbnails;
static std::unordered_set<HWND> g_subclassedLayoutWindows;
struct ShowDesktopThemeEntry
{
    HTHEME theme;
    bool horizontal;
};

static std::unordered_set<HWND> g_subclassedShowDesktop;
static std::unordered_map<HWND, ShowDesktopThemeEntry> g_showDesktopThemes;
static std::unordered_set<HWND> g_hotShowDesktop;
static std::unordered_set<HWND> g_pressedShowDesktop;

enum class LayoutRole : DWORD_PTR
{
    TrayNotify = 1,
    ShrinkForShowDesktop = 2,
    TrayClock = 3
};

static thread_local HWND tl_currentTaskList = nullptr;
static thread_local HWND tl_stackList[8]{};
static thread_local int tl_depth = 0;
static thread_local HWND tl_paintingOverlay = nullptr;
static thread_local bool tl_inOwnPaint = false;

struct OwnPaintGuard
{
    bool prev;
    OwnPaintGuard() : prev(tl_inOwnPaint) { tl_inOwnPaint = true; }
    ~OwnPaintGuard() { tl_inOwnPaint = prev; }
};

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

static bool IsStartMenuExperienceHostWindow(HWND hWnd)
{
    if (!hWnd || !IsWindow(hWnd))
        return false;
    DWORD pid = 0;
    GetWindowThreadProcessId(hWnd, &pid);
    if (!pid || pid == GetCurrentProcessId())
        return false;
    HANDLE hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
    if (!hProc)
        return false;
    wchar_t path[MAX_PATH]{};
    DWORD len = MAX_PATH;
    bool match = false;
    if (QueryFullProcessImageNameW(hProc, 0, path, &len) && len > 0)
    {
        std::wstring s(path, len);
        for (auto& c : s)
            c = static_cast<wchar_t>(std::towlower(c));
        const std::wstring suffix = L"\\startmenuexperiencehost.exe";
        match = s.size() >= suffix.size() && s.compare(s.size() - suffix.size(), suffix.size(), suffix) == 0;
    }
    CloseHandle(hProc);
    return match;
}

static void TrackExtendedUiTheme(HWND hwnd, HTHEME hTheme, LPCWSTR pszClassList)
{
    if (!hTheme || !pszClassList)
        return;
    if (ContainsInsensitive(pszClassList, L"TaskbandExtendedUI"))
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        g_extendedUiThemes.insert(hTheme);
    }
    if (ContainsInsensitive(pszClassList, L"TaskBand2"))
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        g_taskBandThemes.insert(hTheme);
    }
    if (hwnd && ContainsInsensitive(pszClassList, L"Flyout"))
    {
        wchar_t cls[64]{};
        if (GetClassNameW(hwnd, cls, ARRAYSIZE(cls)) && _wcsicmp(cls, L"NotifyIconOverflowWindow") == 0)
        {
            std::lock_guard<std::mutex> lock(g_stateMutex);
            g_overflowFlyoutThemes.insert(hTheme);
        }
    }
}

static bool IsOverflowFlyoutTheme(HTHEME hTheme)
{
    if (!hTheme)
        return false;
    std::lock_guard<std::mutex> lock(g_stateMutex);
    return g_overflowFlyoutThemes.find(hTheme) != g_overflowFlyoutThemes.end();
}

static bool PaintOverflowLinkArea(HDC hdc, LPCRECT pRect)
{
    if (!hdc || !pRect || pRect->right <= pRect->left || pRect->bottom <= pRect->top)
        return false;
    HBRUSH bg = CreateSolidBrush(RGB(0xF1, 0xF5, 0xFB));
    HBRUSH sep1 = CreateSolidBrush(RGB(0xCC, 0xD9, 0xEA));
    HBRUSH sep2 = CreateSolidBrush(RGB(0xD9, 0xE3, 0xF0));
    if (bg)
    {
        FillRect(hdc, pRect, bg);
        DeleteObject(bg);
    }
    if (sep1)
    {
        RECT r1{ pRect->left, pRect->top, pRect->right, pRect->top + 1 };
        FillRect(hdc, &r1, sep1);
        DeleteObject(sep1);
    }
    if (sep2 && (pRect->bottom - pRect->top) > 1)
    {
        RECT r2{ pRect->left, pRect->top + 1, pRect->right, pRect->top + 2 };
        FillRect(hdc, &r2, sep2);
        DeleteObject(sep2);
    }
    return true;
}

static bool IsExtendedUiTheme(HTHEME hTheme)
{
    if (!hTheme)
        return false;
    std::lock_guard<std::mutex> lock(g_stateMutex);
    return g_extendedUiThemes.find(hTheme) != g_extendedUiThemes.end();
}

static bool IsTaskBandTheme(HTHEME hTheme)
{
    if (!hTheme)
        return false;
    std::lock_guard<std::mutex> lock(g_stateMutex);
    return g_taskBandThemes.find(hTheme) != g_taskBandThemes.end();
}

static bool IsTrayWindowHorizontal(HWND hTray)
{
    if (!hTray || !IsWindow(hTray))
        return true;
    RECT rc{};
    if (!GetWindowRect(hTray, &rc))
        return true;
    return (rc.right - rc.left) > (rc.bottom - rc.top);
}

static HWND FindParentTray(HWND hWnd)
{
    HWND cur = hWnd;
    for (int i = 0; i < 8 && cur; ++i)
    {
        wchar_t cls[40]{};
        if (GetClassNameW(cur, cls, ARRAYSIZE(cls)) &&
            (_wcsicmp(cls, L"Shell_TrayWnd") == 0 || _wcsicmp(cls, L"Shell_SecondaryTrayWnd") == 0))
            return cur;
        cur = GetParent(cur);
    }
    return FindWindowW(L"Shell_TrayWnd", nullptr);
}

static bool IsFlyoutLightTargetClass(HWND hWnd)
{
    if (!hWnd || !IsWindow(hWnd))
        return false;
    wchar_t cls[64]{};
    if (!GetClassNameW(hWnd, cls, ARRAYSIZE(cls)))
        return false;
    // Live Win32 HWND proof (REVIEW-409): TaskListOverlayWnd (213x196) is the actual card;
    // TaskListThumbnailWnd (1024x246) is the wide host container and must NEVER be targeted.
    return _wcsicmp(cls, L"TaskListOverlayWnd") == 0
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
    return _wcsicmp(cls, L"TaskListOverlayWnd") == 0;
}

static bool IsThumbnailDiagClass(HWND hWnd, wchar_t (&cls)[64])
{
    cls[0] = L'\0';
    if (!hWnd || !IsWindow(hWnd))
        return false;
    if (!GetClassNameW(hWnd, cls, ARRAYSIZE(cls)))
        return false;
    return _wcsicmp(cls, L"TaskListThumbnailWnd") == 0
        || _wcsicmp(cls, L"TaskListOverlayWnd") == 0;
}

static LPCWSTR StripDarkModePrefixForFlyout(HWND hWnd, LPCWSTR pszClassList, std::wstring& buffer)
{
    if (!pszClassList)
        return pszClassList;
    // Keep explorer.exe taskbar/clock on dark/white-text parts even when global SystemUsesLightTheme=1 for light Jump Lists.
    if (ContainsInsensitive(pszClassList, L"LightMode_"))
    {
        buffer.assign(pszClassList);
        const std::wstring lightTok = L"LightMode_";
        for (size_t pos = 0; pos + lightTok.size() <= buffer.size(); )
        {
            if (_wcsnicmp(buffer.c_str() + pos, lightTok.c_str(), lightTok.size()) == 0)
                buffer.erase(pos, lightTok.size());
            else
                ++pos;
        }
        return buffer.c_str();
    }
    if (!IsFlyoutLightTargetClass(hWnd))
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
    if (g_unloading.load(std::memory_order_acquire) || !hWnd || !IsWindow(hWnd) || !IsWindowOfCurrentProcess(hWnd))
        return;
    if (!IsFlyoutLightTargetClass(hWnd))
        return;
    BOOL useDark = FALSE;
    DwmSetWindowAttribute(hWnd, DWMWA_USE_IMMERSIVE_DARK_MODE_VAL, &useDark, sizeof(useDark));
    if (AllowDarkModeForWindow_fn)
        AllowDarkModeForWindow_fn(hWnd, FALSE);
}

static void SubclassThumbnailWindowIfNew(HWND hWnd);

static BOOL WINAPI SetWindowCompositionAttribute_hook(HWND hWnd, WINDOWCOMPOSITIONATTRIBDATA* pAttrData)
{
    if (!g_unloading && pAttrData && pAttrData->Attrib == WCA_ACCENT_POLICY &&
        pAttrData->pvData && pAttrData->cbData >= sizeof(ACCENT_POLICY))
    {
        wchar_t diagCls[64]{};
        if (IsThumbnailDiagClass(hWnd, diagCls))
        {
            auto* policy = reinterpret_cast<ACCENT_POLICY*>(pAttrData->pvData);
            RECT rcWnd{};
            GetWindowRect(hWnd, &rcWnd);
            Wh_Log(L"WCA class=%s rect=(%ld,%ld,%ld,%ld) state=%d color=0x%08X",
                diagCls, rcWnd.left, rcWnd.top, rcWnd.right, rcWnd.bottom,
                static_cast<int>(policy->AccentState),
                static_cast<unsigned int>(policy->GradientColor));

            if (IsCompositionLightTargetClass(hWnd))
                SubclassThumbnailWindowIfNew(hWnd);
        }
    }
    return SetWindowCompositionAttribute_orig(hWnd, pAttrData);
}

static HTHEME WINAPI OpenThemeData_hook(HWND hwnd, LPCWSTR pszClassList)
{
    if (!g_unloading && IsCompositionLightTargetClass(hwnd))
        SubclassThumbnailWindowIfNew(hwnd);
    std::wstring stripped;
    LPCWSTR effective = !g_unloading ? StripDarkModePrefixForFlyout(hwnd, pszClassList, stripped) : pszClassList;
    HTHEME hTheme = OpenThemeData_orig(hwnd, effective);
    if (!g_unloading && hTheme)
        TrackExtendedUiTheme(hwnd, hTheme, effective);
    return hTheme;
}

static HTHEME WINAPI OpenThemeDataEx_hook(HWND hwnd, LPCWSTR pszClassList, DWORD dwFlags)
{
    if (!g_unloading && IsCompositionLightTargetClass(hwnd))
        SubclassThumbnailWindowIfNew(hwnd);
    std::wstring stripped;
    LPCWSTR effective = !g_unloading ? StripDarkModePrefixForFlyout(hwnd, pszClassList, stripped) : pszClassList;
    HTHEME hTheme = OpenThemeDataEx_orig(hwnd, effective, dwFlags);
    if (!g_unloading && hTheme)
        TrackExtendedUiTheme(hwnd, hTheme, effective);
    return hTheme;
}

static HTHEME WINAPI OpenThemeDataForDpi_hook(HWND hwnd, LPCWSTR pszClassList, UINT dpi)
{
    if (!g_unloading && IsCompositionLightTargetClass(hwnd))
        SubclassThumbnailWindowIfNew(hwnd);
    std::wstring stripped;
    LPCWSTR effective = !g_unloading ? StripDarkModePrefixForFlyout(hwnd, pszClassList, stripped) : pszClassList;
    HTHEME hTheme = OpenThemeDataForDpi_orig(hwnd, effective, dpi);
    if (!g_unloading && hTheme)
        TrackExtendedUiTheme(hwnd, hTheme, effective);
    return hTheme;
}

static HRESULT WINAPI CloseThemeData_hook(HTHEME hTheme)
{
    if (hTheme)
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        g_extendedUiThemes.erase(hTheme);
        g_taskBandThemes.erase(hTheme);
        g_overflowFlyoutThemes.erase(hTheme);
    }
    return CloseThemeData_orig(hTheme);
}

static bool PaintAeroThumbnailGlassFrame(HDC hdc, LPCRECT pRect);

static HRESULT WINAPI DrawThemeBackground_hook(
    HTHEME hTheme, HDC hdc, int iPartId, int iStateId, LPCRECT pRect, LPCRECT pClipRect)
{
    // In W7Aero-Redstone\style.msstyles, TaskbandExtendedUI Win10 shadow parts (11..14)
    // map to incompatible sprites (stray vertical sliver at x~164 and CloseCaption glyph); skip them cleanly.
    if (!g_unloading && IsExtendedUiTheme(hTheme))
    {
        if (iPartId == 11 || iPartId == 12 || iPartId == 13 || iPartId == 14)
            return S_OK;
        if (iPartId == 1 && hdc && pRect && PaintAeroThumbnailGlassFrame(hdc, pRect))
            return S_OK;
    }
    if (!g_unloading && iPartId == 2 && hdc && pRect && IsOverflowFlyoutTheme(hTheme) && PaintOverflowLinkArea(hdc, pRect))
        return S_OK;
    return DrawThemeBackground_orig(hTheme, hdc, iPartId, iStateId, pRect, pClipRect);
}

static HRESULT WINAPI DrawThemeBackgroundEx_hook(
    HTHEME hTheme, HDC hdc, int iPartId, int iStateId, LPCRECT pRect, const DTBGOPTS* pOptions)
{
    if (!g_unloading && IsExtendedUiTheme(hTheme))
    {
        if (iPartId == 11 || iPartId == 12 || iPartId == 13 || iPartId == 14)
            return S_OK;
        if (iPartId == 1 && hdc && pRect && PaintAeroThumbnailGlassFrame(hdc, pRect))
            return S_OK;
    }
    if (!g_unloading && iPartId == 2 && hdc && pRect && IsOverflowFlyoutTheme(hTheme) && PaintOverflowLinkArea(hdc, pRect))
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

static UINT GetWindowDpiSafe(HWND hWnd);

static bool IsLargeTaskbarIconMode(HWND hTray)
{
    if (!hTray || !IsWindow(hTray))
        return true;
    RECT rc{};
    if (!GetWindowRect(hTray, &rc))
        return true;
    const int w = rc.right - rc.left;
    const int h = rc.bottom - rc.top;
    const int dpi = static_cast<int>(GetWindowDpiSafe(hTray));
    if (w > h)
        return h >= MulDiv(36, dpi, 96);
    return w >= MulDiv(52, dpi, 96);
}

static HRESULT WINAPI GetThemeMargins_hook(
    HTHEME hTheme, HDC hdc, int iPartId, int iStateId, int iPropId, LPCRECT prc, MARGINS* pMargins)
{
    HRESULT hr = GetThemeMargins_orig(hTheme, hdc, iPartId, iStateId, iPropId, prc, pMargins);
    if (!g_unloading && SUCCEEDED(hr) && pMargins && iPropId == kTmtContentMargins &&
        (iPartId == 5 || iPartId == 6 || iPartId == 7) && IsTaskBandTheme(hTheme))
    {
        HWND hRef = tl_currentTaskList ? tl_currentTaskList : FindWindowW(L"Shell_TrayWnd", nullptr);
        HWND hTray = FindParentTray(hRef);
        if (IsTrayWindowHorizontal(hTray) && IsLargeTaskbarIconMode(hTray))
        {
            const int pad = MulDiv(16, static_cast<int>(GetWindowDpiSafe(hTray)), 96);
            if (pMargins->cxLeftWidth < pad)
                pMargins->cxLeftWidth = pad;
            if (pMargins->cxRightWidth < pad)
                pMargins->cxRightWidth = pad;
        }
    }
    return hr;
}

static HRESULT WINAPI GetThemePartSize_hook(
    HTHEME hTheme, HDC hdc, int iPartId, int iStateId, LPCRECT prc, THEMESIZE eSize, SIZE* psz)
{
    HRESULT hr = GetThemePartSize_orig(hTheme, hdc, iPartId, iStateId, prc, eSize, psz);
    if (!g_unloading && SUCCEEDED(hr) && psz && iPartId == 5 && psz->cx > 0 && IsTaskBandTheme(hTheme))
    {
        HWND hRef = tl_currentTaskList ? tl_currentTaskList : FindWindowW(L"Shell_TrayWnd", nullptr);
        HWND hTray = FindParentTray(hRef);
        if (IsTrayWindowHorizontal(hTray) && IsLargeTaskbarIconMode(hTray))
        {
            const int minW = WinMimComputeTaskButtonSlotWidth(static_cast<int>(GetWindowDpiSafe(hTray)), true);
            if (psz->cx < minW)
                psz->cx = minW;
        }
    }
    return hr;
}

static BOOL WINAPI ImageList_DrawIndirect_hook(IMAGELISTDRAWPARAMS* pimldp)
{
    if (!g_unloading && pimldp && tl_currentTaskList && pimldp->himl)
    {
        HWND hTray = FindParentTray(tl_currentTaskList);
        const int dpi = static_cast<int>(GetWindowDpiSafe(hTray));
        if (IsLargeTaskbarIconMode(hTray))
        {
            int curW = pimldp->cx;
            int curH = pimldp->cy;
            if (curW == 0 || curH == 0)
                ImageList_GetIconSize(pimldp->himl, &curW, &curH);
            int dx = 0, dy = 0, nw = 0, nh = 0;
            if (WinMimComputeScaledIconTarget(curW, curH, dpi, true, dx, dy, nw, nh))
            {
                IMAGELISTDRAWPARAMS scaled = *pimldp;
                scaled.x += dx;
                scaled.y += dy;
                scaled.cx = nw;
                scaled.cy = nh;
                scaled.fStyle |= ILD_SCALE;
                return ImageList_DrawIndirect_orig(&scaled);
            }
        }
    }
    return ImageList_DrawIndirect_orig(pimldp);
}

static bool PaintAeroThumbnailRimOnly(HDC hdc, int w, int h, int dpi);

static BOOL WINAPI EndPaint_hook(HWND hWnd, const PAINTSTRUCT* lpPaint)
{
    if (!g_unloading && tl_paintingOverlay && tl_paintingOverlay == hWnd && lpPaint && lpPaint->hdc)
    {
        RECT rcWnd{}, rcClient{};
        HMONITOR hm = MonitorFromWindow(hWnd, MONITOR_DEFAULTTONEAREST);
        MONITORINFO mi{ sizeof(mi) };
        if (hm && GetMonitorInfoW(hm, &mi) && GetWindowRect(hWnd, &rcWnd) &&
            WinMimIsEligibleThumbnailBlurRect(rcWnd, mi.rcMonitor) && GetClientRect(hWnd, &rcClient))
        {
            PaintAeroThumbnailRimOnly(lpPaint->hdc,
                rcClient.right - rcClient.left, rcClient.bottom - rcClient.top,
                static_cast<int>(GetWindowDpiSafe(hWnd)));
        }
    }
    return EndPaint_orig(hWnd, lpPaint);
}

static BOOL WINAPI GdiAlphaBlend_hook(
    HDC hdcDest, int xoriginDest, int yoriginDest, int wDest, int hDest,
    HDC hdcSrc, int xoriginSrc, int yoriginSrc, int wSrc, int hSrc, BLENDFUNCTION ftn)
{
    if (!g_unloading && tl_currentTaskList && !tl_inOwnPaint && wDest > 0 && hDest > 0)
    {
        HWND hTray = FindParentTray(tl_currentTaskList);
        if (IsLargeTaskbarIconMode(hTray))
        {
            const int dpi = static_cast<int>(GetWindowDpiSafe(hTray));
            int dx = 0, dy = 0, nw = 0, nh = 0;
            if (WinMimComputeScaledIconTarget(wDest, hDest, dpi, true, dx, dy, nw, nh))
            {
                if (g_scaledIconLogs.fetch_add(1, std::memory_order_relaxed) < 8)
                    Wh_Log(L"GdiAlphaBlend scale icon (%dx%d) -> (%dx%d) at (%d,%d)", wDest, hDest, nw, nh, xoriginDest + dx, yoriginDest + dy);
                return GdiAlphaBlend_orig(hdcDest, xoriginDest + dx, yoriginDest + dy, nw, nh,
                    hdcSrc, xoriginSrc, yoriginSrc, wSrc, hSrc, ftn);
            }
        }
    }
    return GdiAlphaBlend_orig(hdcDest, xoriginDest, yoriginDest, wDest, hDest,
        hdcSrc, xoriginSrc, yoriginSrc, wSrc, hSrc, ftn);
}

static BOOL WINAPI DrawIconEx_hook(
    HDC hdc, int xLeft, int yTop, HICON hIcon, int cxWidth, int cyWidth,
    UINT istepIfAniCur, HBRUSH hbrFlickerFreeDraw, UINT diFlags)
{
    if (!g_unloading && tl_currentTaskList && hIcon)
    {
        int effW = cxWidth;
        int effH = cyWidth;
        if (effW <= 0 || effH <= 0)
        {
            ICONINFO ii{};
            if (GetIconInfo(hIcon, &ii))
            {
                BITMAP bm{};
                HBITMAP hBm = ii.hbmColor ? ii.hbmColor : ii.hbmMask;
                if (hBm && GetObjectW(hBm, sizeof(bm), &bm))
                {
                    effW = bm.bmWidth;
                    effH = ii.hbmColor ? bm.bmHeight : (bm.bmHeight / 2);
                }
                if (ii.hbmColor) DeleteObject(ii.hbmColor);
                if (ii.hbmMask) DeleteObject(ii.hbmMask);
            }
        }
        if (effW > 0 && effH > 0)
        {
            HWND hTray = FindParentTray(tl_currentTaskList);
            const int dpi = static_cast<int>(GetWindowDpiSafe(hTray));
            int dx = 0, dy = 0, nw = 0, nh = 0;
            if (IsLargeTaskbarIconMode(hTray) &&
                WinMimComputeScaledIconTarget(effW, effH, dpi, true, dx, dy, nw, nh))
            {
                return DrawIconEx_orig(hdc, xLeft + dx, yTop + dy, hIcon, nw, nh, istepIfAniCur, hbrFlickerFreeDraw, diFlags);
            }
        }
    }
    return DrawIconEx_orig(hdc, xLeft, yTop, hIcon, cxWidth, cyWidth, istepIfAniCur, hbrFlickerFreeDraw, diFlags);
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

static void PaintCompactChevronHighlight(HWND hWnd, HDC hdc)
{
    if (!g_alphaBlendFn || !hWnd || !hdc)
        return;
    RECT rc{};
    if (!GetClientRect(hWnd, &rc))
        return;
    const int dpi = static_cast<int>(GetWindowDpiSafe(hWnd));
    const int pill = MulDiv(20, dpi, 96);
    const int cw = rc.right - rc.left;
    const int ch = rc.bottom - rc.top;
    if (cw < 8 || ch < 8)
        return;
    const int pw = pill < cw ? pill : cw;
    const int ph = pill < ch ? pill : ch;
    const int px0 = rc.left + (cw - pw) / 2;
    const int py0 = rc.top + (ch - ph) / 2;

    BITMAPINFO bmi{};
    bmi.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
    bmi.bmiHeader.biWidth = pw;
    bmi.bmiHeader.biHeight = -ph;
    bmi.bmiHeader.biPlanes = 1;
    bmi.bmiHeader.biBitCount = 32;
    bmi.bmiHeader.biCompression = BI_RGB;
    void* bits = nullptr;
    HDC mem = CreateCompatibleDC(hdc);
    HBITMAP dib = mem ? CreateDIBSection(hdc, &bmi, DIB_RGB_COLORS, &bits, nullptr, 0) : nullptr;
    if (mem && dib && bits)
    {
        HGDIOBJ old = SelectObject(mem, dib);
        auto* pixels = static_cast<DWORD*>(bits);
        auto pack = [](BYTE r, BYTE g, BYTE b, BYTE a) -> DWORD {
            return (static_cast<DWORD>(a) << 24)
                | (static_cast<DWORD>((r * a + 127) / 255) << 16)
                | (static_cast<DWORD>((g * a + 127) / 255) << 8)
                | static_cast<DWORD>((b * a + 127) / 255);
        };
        for (int y = 0; y < ph; ++y)
        {
            for (int x = 0; x < pw; ++x)
            {
                const bool corner = (x == 0 || x == pw - 1) && (y == 0 || y == ph - 1);
                if (corner)
                {
                    pixels[y * pw + x] = 0;
                    continue;
                }
                const bool outer = (x == 0 || x == pw - 1 || y == 0 || y == ph - 1);
                const bool inner = (x == 1 || x == pw - 2 || y == 1 || y == ph - 2);
                if (outer)
                    pixels[y * pw + x] = pack(18, 40, 64, 150);
                else if (inner)
                    pixels[y * pw + x] = pack(240, 250, 255, 160);
                else
                    pixels[y * pw + x] = pack(215, 240, 255, 68);
            }
        }
        BLENDFUNCTION bf{ AC_SRC_OVER, 0, 255, AC_SRC_ALPHA };
        {
            OwnPaintGuard guard;
            g_alphaBlendFn(hdc, px0, py0, pw, ph, mem, 0, 0, pw, ph, bf);
        }
        SelectObject(mem, old);
    }
    if (dib) DeleteObject(dib);
    if (mem) DeleteDC(mem);
}

static void DrawCompactChevronGlyph(HWND hWnd, HDC hdc)
{
    RECT rc{};
    if (!GetClientRect(hWnd, &rc))
        return;
    const int dpi = static_cast<int>(GetWindowDpiSafe(hWnd));
    const int cx = (rc.left + rc.right) / 2;
    const int cy = (rc.top + rc.bottom) / 2;
    const int halfW = MulDiv(3, dpi, 96);
    HPEN pen = CreatePen(PS_SOLID, 1, RGB(255, 255, 255));
    if (pen)
    {
        HGDIOBJ old = SelectObject(hdc, pen);
        MoveToEx(hdc, cx - halfW, cy + 1, nullptr);
        LineTo(hdc, cx, cy - 2);
        LineTo(hdc, cx + halfW + 1, cy + 2);
        MoveToEx(hdc, cx - halfW, cy + 2, nullptr);
        LineTo(hdc, cx, cy - 1);
        LineTo(hdc, cx + halfW + 1, cy + 3);
        SelectObject(hdc, old);
        DeleteObject(pen);
    }
}

static LRESULT CALLBACK ChevronSubclassProc(HWND hWnd, UINT uMsg, WPARAM wParam, LPARAM lParam, DWORD_PTR)
{
    if (uMsg == WM_ERASEBKGND && !g_unloading.load(std::memory_order_acquire) && g_overflowVisible.load(std::memory_order_acquire))
        return 1;
    if (uMsg == WM_PAINT && !g_unloading.load(std::memory_order_acquire) && g_overflowVisible.load(std::memory_order_acquire))
    {
        PAINTSTRUCT ps{};
        if (HDC hdc = BeginPaint(hWnd, &ps))
        {
            RECT rc{};
            GetClientRect(hWnd, &rc);
            DrawThemeParentBackground(hWnd, hdc, &rc);
            PaintCompactChevronHighlight(hWnd, hdc);
            DrawCompactChevronGlyph(hWnd, hdc);
            EndPaint(hWnd, &ps);
            return 0;
        }
    }
    if (uMsg == WM_NCDESTROY)
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        g_subclassedChevrons.erase(hWnd);
    }
    return DefSubclassProc(hWnd, uMsg, wParam, lParam);
}

static void SubclassChevronIfNew(HWND hChevron)
{
    if (g_unloading.load(std::memory_order_acquire) || !hChevron || !IsWindow(hChevron) || !IsWindowOfCurrentProcess(hChevron))
        return;
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        if (g_unloading.load(std::memory_order_acquire) || g_subclassedChevrons.find(hChevron) != g_subclassedChevrons.end())
            return;
    }
    if (WindhawkUtils::SetWindowSubclassFromAnyThread(hChevron, ChevronSubclassProc, 0))
    {
        bool removeNow = false;
        {
            std::lock_guard<std::mutex> lock(g_stateMutex);
            if (g_unloading.load(std::memory_order_acquire))
                removeNow = true;
            else
                g_subclassedChevrons.insert(hChevron);
        }
        if (removeNow)
            WindhawkUtils::RemoveWindowSubclassFromAnyThread(hChevron, ChevronSubclassProc);
    }
}

static void HideOverflowRim()
{
    HWND hRim = nullptr;
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        hRim = g_overflowRimWnd;
        g_overflowRimOwner = nullptr;
    }
    if (hRim && IsWindow(hRim))
    {
        KillTimer(hRim, kOverflowRimTimerId);
        ShowWindow(hRim, SW_HIDE);
    }
}

static LRESULT CALLBACK WinMimOverflowRimProc(HWND hWnd, UINT uMsg, WPARAM wParam, LPARAM lParam)
{
    switch (uMsg)
    {
        case kWinMimDestroyOverflowRimMsg:
            KillTimer(hWnd, kOverflowRimTimerId);
            DestroyWindow(hWnd);
            return 1;
        case WM_MOUSEACTIVATE:
            return MA_NOACTIVATE;
        case WM_NCHITTEST:
            return HTTRANSPARENT;
        case WM_TIMER:
            if (wParam == kOverflowRimTimerId)
            {
                HWND owner = nullptr;
                {
                    std::lock_guard<std::mutex> lock(g_stateMutex);
                    owner = g_overflowRimOwner;
                }
                if (g_unloading.load(std::memory_order_acquire) || !owner || !IsWindow(owner) || !IsWindowVisible(owner))
                {
                    KillTimer(hWnd, kOverflowRimTimerId);
                    ShowWindow(hWnd, SW_HIDE);
                }
            }
            return 0;
        case WM_DESTROY:
            KillTimer(hWnd, kOverflowRimTimerId);
            return 0;
    }
    return DefWindowProcW(hWnd, uMsg, wParam, lParam);
}

static void UpdateOverflowRimWindow(HWND hOverflow)
{
    if (g_unloading.load(std::memory_order_acquire) || !g_overflowRimClassRegistered || !hOverflow || !IsWindow(hOverflow) || !IsWindowVisible(hOverflow))
        return;
    if (GetWindowThreadProcessId(hOverflow, nullptr) != GetCurrentThreadId())
        return;
    RECT rcClientScreen{};
    if (!GetWindowRect(hOverflow, &rcClientScreen))
        return;
    const int dpi = static_cast<int>(GetWindowDpiSafe(hOverflow));
    const int framePx = MulDiv(6, dpi, 96);
    const int padX = MulDiv(10, dpi, 96);
    const int padTop = MulDiv(8, dpi, 96);
    const int padBottom = MulDiv(8, dpi, 96);
    const int rimX = rcClientScreen.left - framePx - padX;
    const int rimY = rcClientScreen.top - framePx - padTop;
    const int rimW = (rcClientScreen.right - rcClientScreen.left) + (framePx + padX) * 2;
    const int rimH = (rcClientScreen.bottom - rcClientScreen.top) + framePx * 2 + padTop + padBottom;
    if (rimW < 24 || rimH < 24)
        return;

    HWND hRim = nullptr;
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        hRim = g_overflowRimWnd;
    }
    if (!hRim || !IsWindow(hRim))
    {
        hRim = CreateWindowExW_orig(
            WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST,
            kOverflowRimClassName, L"", WS_POPUP,
            rimX, rimY, rimW, rimH, nullptr, nullptr, GetModuleHandleW(nullptr), nullptr);
        if (!hRim)
            return;
        std::lock_guard<std::mutex> lock(g_stateMutex);
        g_overflowRimWnd = hRim;
    }
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        g_overflowRimOwner = hOverflow;
    }

    HDC screenDC = GetDC(nullptr);
    if (!screenDC)
        return;
    HDC memDC = CreateCompatibleDC(screenDC);
    if (!memDC)
    {
        ReleaseDC(nullptr, screenDC);
        return;
    }
    BITMAPINFO bmi{};
    bmi.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
    bmi.bmiHeader.biWidth = rimW;
    bmi.bmiHeader.biHeight = -rimH;
    bmi.bmiHeader.biPlanes = 1;
    bmi.bmiHeader.biBitCount = 32;
    bmi.bmiHeader.biCompression = BI_RGB;
    void* bits = nullptr;
    HBITMAP dib = CreateDIBSection(screenDC, &bmi, DIB_RGB_COLORS, &bits, nullptr, 0);
    if (dib && bits)
    {
        WinMimRenderAeroOverflowRimPixels(static_cast<DWORD*>(bits), rimW, rimH, padX, padTop, padBottom, framePx, dpi);
        HGDIOBJ oldBmp = SelectObject(memDC, dib);
        POINT ptDst{ rimX, rimY };
        SIZE szWnd{ rimW, rimH };
        POINT ptSrc{ 0, 0 };
        BLENDFUNCTION bf{ AC_SRC_OVER, 0, 255, AC_SRC_ALPHA };
        UpdateLayeredWindow(hRim, screenDC, &ptDst, &szWnd, memDC, &ptSrc, 0, &bf, ULW_ALPHA);
        SelectObject(memDC, oldBmp);
        ShowWindow(hRim, SW_SHOWNOACTIVATE);
        SetWindowPos(hRim, HWND_TOPMOST, rimX, rimY, rimW, rimH, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        SetTimer(hRim, kOverflowRimTimerId, 200, nullptr);
    }
    if (dib) DeleteObject(dib);
    DeleteDC(memDC);
    ReleaseDC(nullptr, screenDC);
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
                    // Reserve 6px for WinMimSevenOverflowRim outer Aero glass + 8px gap above taskbar.
                    const int gap = MulDiv(8 + 6, static_cast<int>(GetWindowDpiSafe(hWnd)), 96);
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
    else if (uMsg == WM_STYLECHANGING && wParam == GWL_STYLE && !g_unloading && lParam)
    {
        auto* ss = reinterpret_cast<STYLESTRUCT*>(lParam);
        // Strip non-client frames so OpenGlass does not draw a gray double contour; WinMimSevenOverflowRim renders single Aero glass frame.
        ss->styleNew = ss->styleNew & ~(WS_THICKFRAME | WS_DLGFRAME | WS_CAPTION | WS_BORDER);
    }
    else if (uMsg == WM_SHOWWINDOW)
    {
        const bool vis = (wParam != 0);
        g_overflowVisible.store(vis, std::memory_order_release);
        if (!vis)
        {
            g_overflowLinkHovered = false;
            g_overflowLinkPressed = false;
            HideOverflowRim();
        }
        else
        {
            UpdateOverflowRimWindow(hWnd);
        }
        HWND hTray = FindWindowW(L"Shell_TrayWnd", nullptr);
        HWND hNotify = hTray ? FindWindowExW(hTray, nullptr, L"TrayNotifyWnd", nullptr) : nullptr;
        HWND hChevron = hNotify ? FindWindowExW(hNotify, nullptr, L"Button", nullptr) : nullptr;
        if (hChevron && IsWindow(hChevron))
        {
            SubclassChevronIfNew(hChevron);
            InvalidateRect(hChevron, nullptr, FALSE);
        }
    }
    else if ((uMsg == WM_WINDOWPOSCHANGED || uMsg == WM_SIZE) && !g_unloading)
    {
        LRESULT lr = DefSubclassProc(hWnd, uMsg, wParam, lParam);
        if (IsWindowVisible(hWnd))
            UpdateOverflowRimWindow(hWnd);
        else
            HideOverflowRim();
        return lr;
    }
    else if (uMsg == WM_NCDESTROY)
    {
        g_overflowVisible.store(false, std::memory_order_release);
        g_overflowLinkHovered = false;
        g_overflowLinkPressed = false;
        HideOverflowRim();
        if (HWND hTray = FindWindowW(L"Shell_TrayWnd", nullptr))
        {
            if (HWND hNotify = FindWindowExW(hTray, nullptr, L"TrayNotifyWnd", nullptr))
            {
                if (HWND hChevron = FindWindowExW(hNotify, nullptr, L"Button", nullptr))
                    InvalidateRect(hChevron, nullptr, FALSE);
            }
        }
        std::lock_guard<std::mutex> lock(g_stateMutex);
        g_subclassedPopups.erase(hWnd);
    }
    return DefSubclassProc(hWnd, uMsg, wParam, lParam);
}

static void ApplyAeroPopupFrame(HWND hWnd)
{
    if (g_unloading.load(std::memory_order_acquire) || !hWnd || !IsWindow(hWnd) || !IsWindowOfCurrentProcess(hWnd))
        return;

    // Strip all Win32 NC borders so OpenGlass does not add a gray double frame; WinMimSevenOverflowRim draws the single Aero glass frame.
    LONG_PTR style = GetWindowLongPtrW(hWnd, GWL_STYLE);
    LONG_PTR desired = style & ~(WS_THICKFRAME | WS_DLGFRAME | WS_CAPTION | WS_BORDER);
    if (desired != style)
    {
        SetWindowLongPtrW(hWnd, GWL_STYLE, desired);
        SetWindowPos(hWnd, nullptr, 0, 0, 0, 0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    DWMNCRENDERINGPOLICY policy = DWMNCRP_DISABLED;
    DwmSetWindowAttribute(hWnd, DWMWA_NCRENDERING_POLICY, &policy, sizeof(policy));

    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        if (g_unloading.load(std::memory_order_acquire) || g_subclassedPopups.find(hWnd) != g_subclassedPopups.end())
            return;
    }

    if (WindhawkUtils::SetWindowSubclassFromAnyThread(hWnd, AeroPopupSubclassProc, 0))
    {
        bool removeNow = false;
        {
            std::lock_guard<std::mutex> lock(g_stateMutex);
            if (g_unloading.load(std::memory_order_acquire))
                removeNow = true;
            else
                g_subclassedPopups.insert(hWnd);
        }
        if (removeNow)
            WindhawkUtils::RemoveWindowSubclassFromAnyThread(hWnd, AeroPopupSubclassProc);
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

static bool GetCurrentChildRectInParent(HWND hWnd, HWND hParent, RECT& outRect);

static bool ShouldShowWinMimLangIndicator(HWND hTray)
{
    if (g_unloading.load(std::memory_order_acquire) || !hTray || !IsWindow(hTray) || !IsTrayWindowHorizontal(hTray))
        return false;
    if (GetKeyboardLayoutList(0, nullptr) < 2)
        return false;
    DWORD showStatus = 4, labelVal = 1, sz = sizeof(DWORD);
    RegGetValueW(HKEY_CURRENT_USER, L"Software\\Microsoft\\CTF\\LangBar", L"ShowStatus", RRF_RT_REG_DWORD, nullptr, &showStatus, &sz);
    if (showStatus == 3)
        return false;
    sz = sizeof(DWORD);
    RegGetValueW(HKEY_CURRENT_USER, L"Software\\Microsoft\\CTF\\LangBar", L"Label", RRF_RT_REG_DWORD, nullptr, &labelVal, &sz);
    if (labelVal == 0)
        return false;
    if (HWND hNotify = FindWindowExW(hTray, nullptr, L"TrayNotifyWnd", nullptr))
    {
        if (HWND hInd = FindWindowExW(hNotify, nullptr, L"TrayInputIndicatorWClass", nullptr))
        {
            RECT rc{};
            if (IsWindowVisible(hInd) && GetWindowRect(hInd, &rc) && (rc.right - rc.left) > 4)
                return false;
        }
        if (HWND hCic = FindWindowExW(hNotify, nullptr, L"CiceroUIWndFrame", nullptr))
        {
            RECT rc{};
            if (IsWindowVisible(hCic) && GetWindowRect(hCic, &rc) && (rc.right - rc.left) > 4)
                return false;
        }
    }
    return true;
}

static bool IsExplorerShellOrTrayWindow(HWND hWnd)
{
    if (!hWnd || !IsWindow(hWnd))
        return true;
    wchar_t cls[64]{};
    if (!GetClassNameW(hWnd, cls, ARRAYSIZE(cls)))
        return true;
    return _wcsicmp(cls, L"Shell_TrayWnd") == 0
        || _wcsicmp(cls, L"Shell_SecondaryTrayWnd") == 0
        || _wcsicmp(cls, L"TrayNotifyWnd") == 0
        || _wcsicmp(cls, kLangBarClassName) == 0
        || _wcsicmp(cls, L"Progman") == 0
        || _wcsicmp(cls, L"WorkerW") == 0;
}

static void TrackLastNonTrayForeground()
{
    HWND fg = GetForegroundWindow();
    if (!fg || !IsWindow(fg) || IsExplorerShellOrTrayWindow(fg))
        return;
    HWND root = GetAncestor(fg, GA_ROOT);
    if (root && !IsExplorerShellOrTrayWindow(root))
    {
        g_lastNonTrayFg = root;
        DWORD tid = GetWindowThreadProcessId(root, nullptr);
        GUITHREADINFO gti{ sizeof(gti) };
        if (tid && GetGUIThreadInfo(tid, &gti) && gti.hwndFocus && IsWindow(gti.hwndFocus)
            && (gti.hwndFocus == root || IsChild(root, gti.hwndFocus)))
        {
            g_lastNonTrayFocus = gti.hwndFocus;
        }
    }
}

static bool RestoreTargetForegroundAndFocus(HWND targetRoot, HWND savedFocus)
{
    if (!targetRoot || !IsWindow(targetRoot) || !IsWindowVisible(targetRoot) || IsIconic(targetRoot))
        return false;
    DWORD targetPid = 0;
    DWORD targetTid = GetWindowThreadProcessId(targetRoot, &targetPid);
    if (targetPid)
        AllowSetForegroundWindow(targetPid);
    SetForegroundWindow(targetRoot);
    if (GetForegroundWindow() != targetRoot)
    {
        BringWindowToTop(targetRoot);
        SetForegroundWindow(targetRoot);
    }
    if (GetForegroundWindow() == targetRoot && savedFocus && IsWindow(savedFocus)
        && (savedFocus == targetRoot || IsChild(targetRoot, savedFocus)))
    {
        GUITHREADINFO gti{ sizeof(gti) };
        if (targetTid && (!GetGUIThreadInfo(targetTid, &gti) || gti.hwndFocus != savedFocus))
        {
            DWORD curTid = GetCurrentThreadId();
            bool attached = (targetTid != curTid) && AttachThreadInput(curTid, targetTid, TRUE);
            SetFocus(savedFocus);
            if (attached)
                AttachThreadInput(curTid, targetTid, FALSE);
        }
    }
    return GetForegroundWindow() == targetRoot;
}

static void ActivateKeyboardLayoutViaTsf(HKL nextHkl, HRESULT& outHr)
{
    outHr = E_FAIL;
    HRESULT hrInit = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    const bool needUninit = SUCCEEDED(hrInit);
    WinMimITfInputProcessorProfileMgr* pMgr = nullptr;
    HRESULT hrCreate = CoCreateInstance(
        kClsidTfInputProcessorProfiles,
        nullptr,
        CLSCTX_INPROC_SERVER,
        kIidITfInputProcessorProfileMgr,
        reinterpret_cast<void**>(&pMgr));
    if (SUCCEEDED(hrCreate) && pMgr)
    {
        LANGID langId = LOWORD(reinterpret_cast<ULONG_PTR>(nextHkl));
        outHr = pMgr->ActivateProfile(
            kTfProfileTypeKeyboardLayout,
            langId,
            kGuidNull,
            kGuidNull,
            nextHkl,
            kTfIppmfForSession | kTfIppmfDontCareCurrentInputLanguage);
        pMgr->Release();
    }
    else
    {
        outHr = hrCreate;
    }
    if (needUninit)
        CoUninitialize();
}

static HKL GetActiveDisplayLayout()
{
    HWND fg = GetForegroundWindow();
    HWND target = (!IsExplorerShellOrTrayWindow(fg)) ? GetAncestor(fg, GA_ROOT)
        : ((g_lastNonTrayFg && IsWindow(g_lastNonTrayFg) && !IsExplorerShellOrTrayWindow(g_lastNonTrayFg)) ? g_lastNonTrayFg : nullptr);
    DWORD tid = target ? GetWindowThreadProcessId(target, nullptr) : 0;
    return GetKeyboardLayout(tid);
}

static std::wstring FormatLayoutCode(HKL hkl)
{
    wchar_t buf[16]{};
    LCID lcid = MAKELCID(LOWORD(reinterpret_cast<ULONG_PTR>(hkl)), SORT_DEFAULT);
    if (GetLocaleInfoW(lcid, LOCALE_SISO639LANGNAME, buf, ARRAYSIZE(buf)) > 0)
    {
        std::wstring code(buf);
        for (auto& ch : code)
            ch = static_cast<wchar_t>(std::towupper(ch));
        if (code.size() > 2)
            code.resize(2);
        return code;
    }
    return L"EN";
}

static void CycleRealKeyboardLayout(HWND hLangWnd)
{
    int count = GetKeyboardLayoutList(0, nullptr);
    if (count < 2)
        return;
    std::vector<HKL> list(static_cast<size_t>(count));
    int got = GetKeyboardLayoutList(count, list.data());
    if (got < 2)
        return;

    HWND fgBefore = GetForegroundWindow();
    HWND targetRoot = (!IsExplorerShellOrTrayWindow(fgBefore)) ? GetAncestor(fgBefore, GA_ROOT)
        : ((g_lastNonTrayFg && IsWindow(g_lastNonTrayFg) && !IsExplorerShellOrTrayWindow(g_lastNonTrayFg)) ? g_lastNonTrayFg : nullptr);
    if (!targetRoot || !IsWindow(targetRoot))
        return;

    DWORD tid = GetWindowThreadProcessId(targetRoot, nullptr);
    GUITHREADINFO gti{ sizeof(gti) };
    HWND savedFocus = nullptr;
    if (tid && GetGUIThreadInfo(tid, &gti) && gti.hwndFocus && IsWindow(gti.hwndFocus)
        && (gti.hwndFocus == targetRoot || IsChild(targetRoot, gti.hwndFocus)))
        savedFocus = gti.hwndFocus;
    else if (g_lastNonTrayFocus && IsWindow(g_lastNonTrayFocus)
        && (g_lastNonTrayFocus == targetRoot || IsChild(targetRoot, g_lastNonTrayFocus)))
        savedFocus = g_lastNonTrayFocus;

    RestoreTargetForegroundAndFocus(targetRoot, savedFocus);
    HWND targetWnd = savedFocus ? savedFocus : targetRoot;

    HKL before = GetKeyboardLayout(tid);
    int nextIdx = 0;
    for (int i = 0; i < got; ++i)
    {
        if (list[i] == before)
        {
            nextIdx = (i + 1) % got;
            break;
        }
    }
    HKL nextHkl = list[nextIdx];

    HRESULT tsfHr = E_FAIL;
    ActivateKeyboardLayoutViaTsf(nextHkl, tsfHr);

    HKL after = GetKeyboardLayout(tid);
    if (after == before)
    {
        DWORD_PTR res = 0;
        SendMessageTimeoutW(targetWnd, WM_INPUTLANGCHANGEREQUEST, 0, reinterpret_cast<LPARAM>(nextHkl),
            SMTO_ABORTIFHUNG | SMTO_NORMAL, 250, &res);
        after = GetKeyboardLayout(tid);
        if (after == before && targetWnd != targetRoot)
        {
            SendMessageTimeoutW(targetRoot, WM_INPUTLANGCHANGEREQUEST, 0, reinterpret_cast<LPARAM>(nextHkl),
                SMTO_ABORTIFHUNG | SMTO_NORMAL, 250, &res);
            after = GetKeyboardLayout(tid);
        }
    }
    if (HWND hTray = GetParent(hLangWnd))
        PostMessageW(hTray, WM_INPUTLANGCHANGEREQUEST, 0, reinterpret_cast<LPARAM>(nextHkl));

    if (GetForegroundWindow() != targetRoot)
        RestoreTargetForegroundAndFocus(targetRoot, savedFocus);

    HWND fgAfter = GetForegroundWindow();
    Wh_Log(L"LangBar switch root=0x%p focus=0x%p tid=%lu fgBefore=0x%p fgAfter=0x%p tsfHr=0x%08X before=0x%p next=0x%p after=0x%p",
        targetRoot, targetWnd, tid, fgBefore, fgAfter, static_cast<unsigned int>(tsfHr), before, nextHkl, after);
}

static LRESULT CALLBACK WinMimLangBarProc(HWND hWnd, UINT uMsg, WPARAM wParam, LPARAM lParam)
{
    switch (uMsg)
    {
        case kWinMimDestroyLangBarMsg:
            KillTimer(hWnd, kLangBarTimerId);
            DestroyWindow(hWnd);
            return 1;
        case WM_MOUSEACTIVATE:
        {
            TrackLastNonTrayForeground();
            return MA_NOACTIVATE;
        }
        case WM_TIMER:
            if (wParam == kLangBarTimerId && !g_unloading.load(std::memory_order_acquire))
            {
                TrackLastNonTrayForeground();
                InvalidateRect(hWnd, nullptr, FALSE);
            }
            return 0;
        case WM_INPUTLANGCHANGE:
            InvalidateRect(hWnd, nullptr, FALSE);
            return 0;
        case WM_MOUSEMOVE:
            if (!g_langBarHovered)
            {
                g_langBarHovered = true;
                TRACKMOUSEEVENT tme{ sizeof(tme), TME_LEAVE, hWnd, 0 };
                TrackMouseEvent(&tme);
                InvalidateRect(hWnd, nullptr, FALSE);
            }
            return 0;
        case WM_MOUSELEAVE:
            if (g_langBarHovered)
            {
                g_langBarHovered = false;
                InvalidateRect(hWnd, nullptr, FALSE);
            }
            return 0;
        case WM_LBUTTONDOWN:
            // Preserve active app root & focused child before click completion.
            TrackLastNonTrayForeground();
            return 0;
        case WM_LBUTTONUP:
            if (!g_unloading.load(std::memory_order_acquire))
            {
                CycleRealKeyboardLayout(hWnd);
                InvalidateRect(hWnd, nullptr, FALSE);
            }
            return 0;
        case WM_RBUTTONDOWN:
            TrackLastNonTrayForeground();
            return 0;
        case WM_RBUTTONUP:
            // Suppress ordinary taskbar context menu and keep target app focused.
            if (!g_unloading.load(std::memory_order_acquire) && g_lastNonTrayFg)
                RestoreTargetForegroundAndFocus(g_lastNonTrayFg, g_lastNonTrayFocus);
            return 0;
        case WM_CONTEXTMENU:
            // Suppress ordinary taskbar context menu on the language indicator.
            return 0;
        case WM_ERASEBKGND:
            return 1;
        case WM_PAINT:
        {
            PAINTSTRUCT ps{};
            if (HDC hdc = BeginPaint(hWnd, &ps))
            {
                RECT rc{};
                GetClientRect(hWnd, &rc);
                HWND hTray = GetParent(hWnd);
                UINT dpi = GetWindowDpiSafe(hTray);
                // Paint taskbar glass backdrop directly without BitBlt self-feedback from GetDC(hTray).
                DrawThemeParentBackground(hWnd, hdc, &rc);
                if (g_langBarHovered && g_alphaBlendFn)
                {
                    int w = rc.right - rc.left;
                    int h = rc.bottom - rc.top;
                    if (w > 2 && h > 4)
                    {
                        BITMAPINFO bmi{};
                        bmi.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
                        bmi.bmiHeader.biWidth = w;
                        bmi.bmiHeader.biHeight = -h;
                        bmi.bmiHeader.biPlanes = 1;
                        bmi.bmiHeader.biBitCount = 32;
                        bmi.bmiHeader.biCompression = BI_RGB;
                        void* bits = nullptr;
                        HDC mem = CreateCompatibleDC(hdc);
                        HBITMAP bmp = mem ? CreateDIBSection(hdc, &bmi, DIB_RGB_COLORS, &bits, nullptr, 0) : nullptr;
                        if (mem && bmp && bits)
                        {
                            HGDIOBJ old = SelectObject(mem, bmp);
                            auto* px = static_cast<DWORD*>(bits);
                            for (int i = 0; i < w * h; ++i)
                                px[i] = (static_cast<DWORD>(52) << 24) | (static_cast<DWORD>(52) << 16) | (static_cast<DWORD>(52) << 8) | 52;
                            BLENDFUNCTION bf{ AC_SRC_OVER, 0, 255, AC_SRC_ALPHA };
                            {
                                OwnPaintGuard guard;
                                g_alphaBlendFn(hdc, 0, 0, w, h, mem, 0, 0, w, h, bf);
                            }
                            SelectObject(mem, old);
                        }
                        if (bmp) DeleteObject(bmp);
                        if (mem) DeleteDC(mem);
                    }
                }
                int saved = SaveDC(hdc);
                HFONT font = CreateFontW(-MulDiv(9, static_cast<int>(dpi), 72), 0, 0, 0, FW_NORMAL, FALSE, FALSE, FALSE,
                    DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, CLEARTYPE_QUALITY, DEFAULT_PITCH | FF_SWISS, L"Segoe UI");
                if (font) SelectObject(hdc, font);
                SetBkMode(hdc, TRANSPARENT);
                std::wstring code = FormatLayoutCode(GetActiveDisplayLayout());
                RECT rcText = rc;
                OffsetRect(&rcText, 0, -MulDiv(2, static_cast<int>(dpi), 96));
                RECT shRc = rcText;
                OffsetRect(&shRc, 1, 1);
                SetTextColor(hdc, RGB(12, 32, 52));
                DrawTextW(hdc, code.c_str(), -1, &shRc, DT_SINGLELINE | DT_CENTER | DT_VCENTER | DT_NOPREFIX);
                SetTextColor(hdc, RGB(255, 255, 255));
                DrawTextW(hdc, code.c_str(), -1, &rcText, DT_SINGLELINE | DT_CENTER | DT_VCENTER | DT_NOPREFIX);
                RestoreDC(hdc, saved);
                if (font) DeleteObject(font);
                EndPaint(hWnd, &ps);
            }
            return 0;
        }
        case WM_DESTROY:
            KillTimer(hWnd, kLangBarTimerId);
            return 0;
    }
    return DefWindowProcW(hWnd, uMsg, wParam, lParam);
}

static bool NeedsLangBarSync(HWND hTray)
{
    if (!ShouldShowWinMimLangIndicator(hTray))
        return false;
    HWND hLang = nullptr;
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        auto it = g_langBarWindows.find(hTray);
        if (it != g_langBarWindows.end())
            hLang = it->second;
    }
    return !hLang || !IsWindow(hLang) || !IsWindowVisible(hLang);
}

static int MeasureTrayNotifyLeftUsed(HWND hNotify)
{
    if (!hNotify || !IsWindow(hNotify))
        return 0;
    int maxRight = 0;
    static const wchar_t* const kLeftClasses[] = { L"Button", L"SysPager", L"ToolbarWindow32" };
    for (const wchar_t* cls : kLeftClasses)
    {
        HWND hChild = nullptr;
        while ((hChild = FindWindowExW(hNotify, hChild, cls, nullptr)))
        {
            if (!IsWindowVisible(hChild))
                continue;
            RECT rcChild{};
            if (GetCurrentChildRectInParent(hChild, hNotify, rcChild) && rcChild.right > maxRight)
                maxRight = rcChild.right;
        }
    }
    return maxRight;
}

static bool NeedsTrayNonOverlapFix(HWND hTray)
{
    if (!hTray || !IsWindow(hTray) || !IsTrayWindowHorizontal(hTray))
        return false;
    HWND hNotify = FindWindowExW(hTray, nullptr, L"TrayNotifyWnd", nullptr);
    if (!hNotify)
        return false;
    HWND hClock = FindWindowExW(hNotify, nullptr, L"TrayClockWClass", nullptr);
    HWND hPager = FindWindowExW(hNotify, nullptr, L"SysPager", nullptr);
    if (!hClock || !hPager || !IsWindowVisible(hClock) || !IsWindowVisible(hPager))
        return false;
    RECT rcClock{}, rcPager{};
    if (!GetWindowRect(hClock, &rcClock) || !GetWindowRect(hPager, &rcPager))
        return false;
    return rcClock.left < rcPager.right;
}

static void EnsureLangBarWindowForTray(HWND hTray)
{
    if (g_unloading.load(std::memory_order_acquire) || !g_langBarClassRegistered || !hTray || !IsWindow(hTray))
        return;
    HWND hNotify = FindWindowExW(hTray, nullptr, L"TrayNotifyWnd", nullptr);
    // Create/update WinMimSevenLangBar strictly on the tray's own UI thread to avoid cross-thread unload hazards.
    if (GetWindowThreadProcessId(hTray, nullptr) != GetCurrentThreadId())
    {
        if (hNotify)
            PostMessageW(hNotify, kWinMimDeferredRefreshMsg, 0, 0);
        return;
    }
    bool show = ShouldShowWinMimLangIndicator(hTray);
    HWND hLang = nullptr;
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        auto it = g_langBarWindows.find(hTray);
        if (it != g_langBarWindows.end())
            hLang = it->second;
    }
    if (!show)
    {
        if (hLang && IsWindow(hLang))
            ShowWindow(hLang, SW_HIDE);
        if (g_langBarLogs.fetch_add(1, std::memory_order_relaxed) < 6)
        {
            int layouts = GetKeyboardLayoutList(0, nullptr);
            DWORD showStatus = 99, labelVal = 99, sz = sizeof(DWORD);
            RegGetValueW(HKEY_CURRENT_USER, L"Software\\Microsoft\\CTF\\LangBar", L"ShowStatus", RRF_RT_REG_DWORD, nullptr, &showStatus, &sz);
            sz = sizeof(DWORD);
            RegGetValueW(HKEY_CURRENT_USER, L"Software\\Microsoft\\CTF\\LangBar", L"Label", RRF_RT_REG_DWORD, nullptr, &labelVal, &sz);
            HWND hInd = hNotify ? FindWindowExW(hNotify, nullptr, L"TrayInputIndicatorWClass", nullptr) : nullptr;
            Wh_Log(L"LangBar gate=0 layouts=%d showStatus=%lu label=%lu nativeIndVis=%d tid=%lu",
                layouts, showStatus, labelVal, (hInd && IsWindowVisible(hInd)) ? 1 : 0, GetCurrentThreadId());
        }
        return;
    }
    RECT rcNotify{}, rcTray{};
    if (!hNotify || !GetWindowRect(hNotify, &rcNotify) || !GetClientRect(hTray, &rcTray))
        return;
    POINT pt{ rcNotify.left, rcNotify.top };
    ScreenToClient(hTray, &pt);
    const int dpi = static_cast<int>(GetWindowDpiSafe(hTray));
    const int langW = MulDiv(26, dpi, 96);
    const int gap = MulDiv(14, dpi, 96);
    const int trayH = rcTray.bottom - rcTray.top;
    const int x = (pt.x > langW + gap) ? (pt.x - langW - gap) : 0;
    if (!hLang || !IsWindow(hLang))
    {
        SetLastError(0);
        hLang = CreateWindowExW_orig(0, kLangBarClassName, L"", WS_CHILD | WS_VISIBLE | WS_CLIPSIBLINGS,
            x, 0, langW, trayH, hTray, nullptr, GetModuleHandleW(nullptr), nullptr);
        DWORD createErr = GetLastError();
        if (hLang)
        {
            SetTimer(hLang, kLangBarTimerId, 250, nullptr);
            std::lock_guard<std::mutex> lock(g_stateMutex);
            g_langBarWindows[hTray] = hLang;
        }
        if (g_langBarLogs.fetch_add(1, std::memory_order_relaxed) < 6)
        {
            int layouts = GetKeyboardLayoutList(0, nullptr);
            Wh_Log(L"LangBar create hwnd=0x%p err=%lu rect=(%d,0,%d,%d) layouts=%d tid=%lu",
                hLang, createErr, x, x + langW, trayH, layouts, GetCurrentThreadId());
        }
    }
    else
    {
        SetWindowPos(hLang, HWND_TOP, x, 0, langW, trayH, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        InvalidateRect(hLang, nullptr, FALSE);
    }
}

static bool TryShowWin7JumpListForTaskButton(HWND hTaskList, const POINT& ptClient);

static LRESULT CALLBACK TaskListSubclassProc(HWND hWnd, UINT uMsg, WPARAM wParam, LPARAM lParam, DWORD_PTR)
{
    if (uMsg == WM_WINDOWPOSCHANGING && !g_unloading)
    {
        auto* wp = reinterpret_cast<WINDOWPOS*>(lParam);
        if (wp)
        {
            HWND hTray = FindParentTray(hWnd);
            const bool horizontal = IsTrayWindowHorizontal(hTray);
            const int dpi = static_cast<int>(GetWindowDpiSafe(hTray));
            const int langReserve = ShouldShowWinMimLangIndicator(hTray) ? MulDiv(40, dpi, 96) : 0;
            RECT rcCur{};
            HWND hParent = GetParent(hWnd);
            const bool hasCur = hParent && GetCurrentChildRectInParent(hWnd, hParent, rcCur);
            WinMimAdjustTaskListWindowPos(*wp, rcCur, hasCur, horizontal, dpi, langReserve);
        }
    }
    else if (uMsg == WM_RBUTTONUP && !g_unloading && (GetKeyState(VK_SHIFT) & 0x8000) == 0)
    {
        POINT pt{ static_cast<short>(LOWORD(lParam)), static_cast<short>(HIWORD(lParam)) };
        if (TryShowWin7JumpListForTaskButton(hWnd, pt))
        {
            g_absorbContextMenuUntil = GetTickCount64() + 400;
            return 0;
        }
    }
    else if (uMsg == WM_CONTEXTMENU && !g_unloading && GetTickCount64() < g_absorbContextMenuUntil)
    {
        g_absorbContextMenuUntil = 0;
        return 0;
    }
    else if (uMsg == WM_PAINT || uMsg == WM_PRINTCLIENT)
    {
        {
            std::lock_guard<std::mutex> lock(g_stateMutex);
            g_taskButtonHits[hWnd].clear();
        }
        PushTaskList(hWnd);
        LRESULT ret = DefSubclassProc(hWnd, uMsg, wParam, lParam);
        PopTaskList();
        return ret;
    }
    else if (uMsg == WM_THEMECHANGED || uMsg == WM_DWMCOMPOSITIONCHANGED)
    {
        CloseCachedTheme(hWnd);
    }
    else if (uMsg == WM_NCDESTROY)
    {
        CloseCachedTheme(hWnd);
        std::lock_guard<std::mutex> lock(g_stateMutex);
        g_subclassedTaskLists.erase(hWnd);
        g_taskButtonHits.erase(hWnd);
    }
    return DefSubclassProc(hWnd, uMsg, wParam, lParam);
}

static bool GetCurrentChildRectInParent(HWND hWnd, HWND hParent, RECT& outRect)
{
    if (!hWnd || !hParent || !IsWindow(hWnd) || !IsWindow(hParent))
        return false;
    RECT rcScreen{};
    if (!GetWindowRect(hWnd, &rcScreen))
        return false;
    POINT pt{ rcScreen.left, rcScreen.top };
    if (!ScreenToClient(hParent, &pt))
        return false;
    outRect.left = pt.x;
    outRect.top = pt.y;
    outRect.right = pt.x + (rcScreen.right - rcScreen.left);
    outRect.bottom = pt.y + (rcScreen.bottom - rcScreen.top);
    return true;
}

static void RefreshTaskbarLayout();
static void EnsureOverlayWinEventHook(HWND hTray);

static LRESULT CALLBACK LayoutSubclassProc(HWND hWnd, UINT uMsg, WPARAM wParam, LPARAM lParam, DWORD_PTR dwRefData)
{
    const auto role = static_cast<LayoutRole>(dwRefData);
    if (uMsg == kWinMimCleanupOverlayHookMsg && role == LayoutRole::TrayNotify)
    {
        if (g_overlayEventHook && g_overlayEventHookTid == GetCurrentThreadId())
        {
            UnhookWinEvent(g_overlayEventHook);
            g_overlayEventHook = nullptr;
            g_overlayEventHookTid = 0;
        }
        return 1;
    }
    if (uMsg == kWinMimDeferredRefreshMsg && role == LayoutRole::TrayNotify)
    {
        if (!g_unloading.load(std::memory_order_acquire))
        {
            HWND hTray = FindParentTray(hWnd);
            if (hTray)
                EnsureOverlayWinEventHook(hTray);
            RefreshTaskbarLayout();
        }
        return 0;
    }
    if (uMsg == WM_WINDOWPOSCHANGED && role == LayoutRole::TrayNotify && !g_unloading.load(std::memory_order_acquire))
    {
        LRESULT lr = DefSubclassProc(hWnd, uMsg, wParam, lParam);
        HWND hTray = FindParentTray(hWnd);
        if (hTray)
        {
            bool needLang = NeedsLangBarSync(hTray);
            if (!needLang && ShouldShowWinMimLangIndicator(hTray))
            {
                HWND hLang = nullptr;
                {
                    std::lock_guard<std::mutex> lock(g_stateMutex);
                    auto it = g_langBarWindows.find(hTray);
                    if (it != g_langBarWindows.end())
                        hLang = it->second;
                }
                RECT rcNotify{}, rcLang{};
                if (hLang && IsWindow(hLang) && GetWindowRect(hWnd, &rcNotify) && GetWindowRect(hLang, &rcLang))
                {
                    POINT ptN{ rcNotify.left, rcNotify.top }, ptL{ rcLang.left, rcLang.top };
                    ScreenToClient(hTray, &ptN);
                    ScreenToClient(hTray, &ptL);
                    const int dpi = static_cast<int>(GetWindowDpiSafe(hTray));
                    const int langW = MulDiv(26, dpi, 96);
                    const int gap = MulDiv(14, dpi, 96);
                    const int targetX = (ptN.x > langW + gap) ? (ptN.x - langW - gap) : 0;
                    if (ptL.x != targetX)
                        needLang = true;
                }
            }
            if (needLang)
                EnsureLangBarWindowForTray(hTray);
        }
        return lr;
    }
    if (uMsg == WM_WINDOWPOSCHANGING && !g_unloading.load(std::memory_order_acquire))
    {
        LRESULT lr = DefSubclassProc(hWnd, uMsg, wParam, lParam);
        auto* wp = reinterpret_cast<WINDOWPOS*>(lParam);
        if (wp)
        {
            HWND hTray = FindParentTray(hWnd);
            const bool horizontal = IsTrayWindowHorizontal(hTray);
            const int dpi = static_cast<int>(GetWindowDpiSafe(hTray));
            const int extra = MulDiv(10, dpi, 96);
            if (role == LayoutRole::TrayClock)
            {
                HWND hParent = GetParent(hWnd);
                RECT rcParent{};
                if (hParent && GetClientRect(hParent, &rcParent))
                {
                    RECT rcCur{};
                    const bool hasCur = GetCurrentChildRectInParent(hWnd, hParent, rcCur);
                    const int minLeftPx = horizontal ? MeasureTrayNotifyLeftUsed(hParent) : 0;
                    WinMimAdjustTrayClockWindowPos(*wp, rcParent, rcCur, hasCur, horizontal, dpi, minLeftPx);
                }
            }
            else if (horizontal)
            {
                if (role == LayoutRole::TrayNotify)
                {
                    RECT rcTray{};
                    if (hTray && GetClientRect(hTray, &rcTray))
                    {
                        RECT rcCur{};
                        const bool hasCur = GetCurrentChildRectInParent(hWnd, hTray, rcCur);
                        const int leftUsed = MeasureTrayNotifyLeftUsed(hWnd);
                        HWND hClock = FindWindowExW(hWnd, nullptr, L"TrayClockWClass", nullptr);
                        RECT rcClock{};
                        const int clockW = (hClock && GetWindowRect(hClock, &rcClock)) ? (rcClock.right - rcClock.left) : 0;
                        const int minRequiredW = WinMimComputeTrayNotifyMinWidth(leftUsed, clockW, dpi);
                        WinMimAdjustTrayNotifyWindowPos(*wp, rcTray, rcCur, hasCur, horizontal, dpi, minRequiredW);
                    }
                    else
                    {
                        if (!(wp->flags & SWP_NOMOVE))
                            wp->x -= extra;
                        if (!(wp->flags & SWP_NOSIZE))
                            wp->cx += extra;
                    }
                }
                else if (role == LayoutRole::ShrinkForShowDesktop)
                {
                    const int langReserve = ShouldShowWinMimLangIndicator(hTray) ? MulDiv(40, dpi, 96) : 0;
                    const int total = extra + langReserve;
                    if (!(wp->flags & SWP_NOSIZE) && wp->cx > total + 32)
                        wp->cx -= total;
                }
            }
        }
        return lr;
    }
    else if (uMsg == WM_NCDESTROY)
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        g_subclassedLayoutWindows.erase(hWnd);
    }
    return DefSubclassProc(hWnd, uMsg, wParam, lParam);
}

static void CloseCachedShowDesktopTheme(HWND hWnd)
{
    HTHEME old = nullptr;
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        auto it = g_showDesktopThemes.find(hWnd);
        if (it != g_showDesktopThemes.end())
        {
            old = it->second.theme;
            g_showDesktopThemes.erase(it);
        }
    }
    if (old)
        CloseThemeData(old);
}

static HTHEME GetShowDesktopTheme(HWND hWnd, bool horizontal)
{
    HTHEME stale = nullptr;
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        auto it = g_showDesktopThemes.find(hWnd);
        if (it != g_showDesktopThemes.end())
        {
            if (it->second.horizontal == horizontal)
                return it->second.theme;
            stale = it->second.theme;
            g_showDesktopThemes.erase(it);
        }
    }
    if (stale)
        CloseThemeData(stale);
    HTHEME hTheme = OpenThemeData(hWnd, horizontal ? L"ShowDesktop::Button" : L"VerticalShowDesktop::Button");
    if (!hTheme)
        return nullptr;
    std::lock_guard<std::mutex> lock(g_stateMutex);
    auto [it, inserted] = g_showDesktopThemes.emplace(hWnd, ShowDesktopThemeEntry{ hTheme, horizontal });
    if (!inserted)
    {
        CloseThemeData(hTheme);
        return it->second.theme;
    }
    return hTheme;
}

static void PaintShowDesktopButton(HWND hWnd, HDC hdc)
{
    RECT rc{};
    if (!GetClientRect(hWnd, &rc) || rc.right <= rc.left || rc.bottom <= rc.top)
        return;

    HWND hTray = FindParentTray(hWnd);
    const bool horizontal = IsTrayWindowHorizontal(hTray);
    bool isHot = false;
    bool isPressed = false;
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        isHot = g_hotShowDesktop.find(hWnd) != g_hotShowDesktop.end();
        isPressed = g_pressedShowDesktop.find(hWnd) != g_pressedShowDesktop.end();
    }
    const int stateId = isPressed ? 3 : (isHot ? 2 : 1);

    DrawThemeParentBackground(hWnd, hdc, &rc);

    HTHEME hTheme = IsThemeActive() ? GetShowDesktopTheme(hWnd, horizontal) : nullptr;
    if (hTheme && SUCCEEDED(DrawThemeBackground(hTheme, hdc, 0, stateId, &rc, nullptr)))
        return;

    // Fallback crisp Windows 7 Aero Show Desktop bevel if theme part unavailable.
    const int saved = SaveDC(hdc);
    HPEN pDark = CreatePen(PS_SOLID, 1, RGB(28, 56, 86));
    HPEN pLight = CreatePen(PS_SOLID, 1, RGB(230, 245, 255));
    if (pDark)
    {
        SelectObject(hdc, pDark);
        MoveToEx(hdc, rc.left, rc.top, nullptr);
        LineTo(hdc, rc.left, rc.bottom);
        MoveToEx(hdc, rc.right - 1, rc.top, nullptr);
        LineTo(hdc, rc.right - 1, rc.bottom);
        DeleteObject(pDark);
    }
    if (pLight)
    {
        SelectObject(hdc, pLight);
        MoveToEx(hdc, rc.left + 1, rc.top + 1, nullptr);
        LineTo(hdc, rc.left + 1, rc.bottom - 1);
        MoveToEx(hdc, rc.left + 1, rc.top + 1, nullptr);
        LineTo(hdc, rc.right - 1, rc.top + 1);
        DeleteObject(pLight);
    }
    RestoreDC(hdc, saved);
}

static LRESULT CALLBACK ShowDesktopSubclassProc(HWND hWnd, UINT uMsg, WPARAM wParam, LPARAM lParam, DWORD_PTR)
{
    if (uMsg == WM_WINDOWPOSCHANGING && !g_unloading)
    {
        LRESULT lr = DefSubclassProc(hWnd, uMsg, wParam, lParam);
        auto* wp = reinterpret_cast<WINDOWPOS*>(lParam);
        HWND hParent = GetParent(hWnd);
        HWND hTray = FindParentTray(hWnd);
        RECT rcParent{};
        if (wp && hParent && GetClientRect(hParent, &rcParent))
        {
            const bool horizontal = IsTrayWindowHorizontal(hTray);
            RECT rcClamped = rcParent;
            RECT rcTray{};
            if (hTray && GetClientRect(hTray, &rcTray))
            {
                POINT ptTray[2]{ { rcTray.left, rcTray.top }, { rcTray.right, rcTray.bottom } };
                MapWindowPoints(hTray, hParent, ptTray, 2);
                rcClamped = WinMimClampRectToVisibleTray(rcParent, horizontal ? ptTray[1].x : ptTray[1].y, horizontal);
            }
            RECT rcCur{};
            const bool hasCur = GetCurrentChildRectInParent(hWnd, hParent, rcCur);
            const int dpi = static_cast<int>(GetWindowDpiSafe(hTray));
            WinMimAdjustShowDesktopWindowPos(*wp, rcClamped, rcCur, hasCur, horizontal, dpi);
        }
        return lr;
    }
    if (uMsg == WM_ERASEBKGND && !g_unloading)
        return 1;
    if (uMsg == WM_PAINT && !g_unloading)
    {
        PAINTSTRUCT ps{};
        if (HDC hdc = BeginPaint(hWnd, &ps))
        {
            PaintShowDesktopButton(hWnd, hdc);
            EndPaint(hWnd, &ps);
            return 0;
        }
    }
    else if (uMsg == WM_MOUSEMOVE && !g_unloading)
    {
        bool changed = false;
        {
            std::lock_guard<std::mutex> lock(g_stateMutex);
            changed = g_hotShowDesktop.insert(hWnd).second;
        }
        if (changed)
        {
            TRACKMOUSEEVENT tme{ sizeof(tme), TME_LEAVE, hWnd, 0 };
            TrackMouseEvent(&tme);
            InvalidateRect(hWnd, nullptr, FALSE);
        }
    }
    else if (uMsg == WM_MOUSELEAVE)
    {
        bool changed = false;
        {
            std::lock_guard<std::mutex> lock(g_stateMutex);
            changed = (g_hotShowDesktop.erase(hWnd) > 0) | (g_pressedShowDesktop.erase(hWnd) > 0);
        }
        if (changed)
            InvalidateRect(hWnd, nullptr, FALSE);
    }
    else if (uMsg == WM_LBUTTONDOWN && !g_unloading)
    {
        {
            std::lock_guard<std::mutex> lock(g_stateMutex);
            g_pressedShowDesktop.insert(hWnd);
        }
        InvalidateRect(hWnd, nullptr, FALSE);
    }
    else if (uMsg == WM_LBUTTONUP || uMsg == WM_CAPTURECHANGED)
    {
        bool changed = false;
        {
            std::lock_guard<std::mutex> lock(g_stateMutex);
            changed = (g_pressedShowDesktop.erase(hWnd) > 0);
        }
        if (changed)
            InvalidateRect(hWnd, nullptr, FALSE);
    }
    else if (uMsg == WM_THEMECHANGED || uMsg == WM_DWMCOMPOSITIONCHANGED)
    {
        CloseCachedShowDesktopTheme(hWnd);
        InvalidateRect(hWnd, nullptr, TRUE);
    }
    else if (uMsg == WM_NCDESTROY)
    {
        CloseCachedShowDesktopTheme(hWnd);
        std::lock_guard<std::mutex> lock(g_stateMutex);
        g_subclassedShowDesktop.erase(hWnd);
        g_hotShowDesktop.erase(hWnd);
        g_pressedShowDesktop.erase(hWnd);
    }
    return DefSubclassProc(hWnd, uMsg, wParam, lParam);
}

static void SubclassLayoutWindowIfNew(HWND hWnd, LayoutRole role)
{
    if (g_unloading.load(std::memory_order_acquire) || !hWnd || !IsWindow(hWnd) || !IsWindowOfCurrentProcess(hWnd))
        return;
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        if (g_unloading.load(std::memory_order_acquire) || g_subclassedLayoutWindows.find(hWnd) != g_subclassedLayoutWindows.end())
            return;
    }
    if (WindhawkUtils::SetWindowSubclassFromAnyThread(hWnd, LayoutSubclassProc, static_cast<DWORD_PTR>(role)))
    {
        bool removeNow = false;
        {
            std::lock_guard<std::mutex> lock(g_stateMutex);
            if (g_unloading.load(std::memory_order_acquire))
                removeNow = true;
            else
                g_subclassedLayoutWindows.insert(hWnd);
        }
        if (removeNow)
            WindhawkUtils::RemoveWindowSubclassFromAnyThread(hWnd, LayoutSubclassProc);
        else if (role == LayoutRole::TrayNotify)
            PostMessageW(hWnd, kWinMimDeferredRefreshMsg, 0, 0);
    }
}

static void SubclassShowDesktopIfNew(HWND hWnd)
{
    if (g_unloading.load(std::memory_order_acquire) || !hWnd || !IsWindow(hWnd) || !IsWindowOfCurrentProcess(hWnd))
        return;
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        if (g_unloading.load(std::memory_order_acquire) || g_subclassedShowDesktop.find(hWnd) != g_subclassedShowDesktop.end())
            return;
    }
    if (WindhawkUtils::SetWindowSubclassFromAnyThread(hWnd, ShowDesktopSubclassProc, 0))
    {
        bool removeNow = false;
        {
            std::lock_guard<std::mutex> lock(g_stateMutex);
            if (g_unloading.load(std::memory_order_acquire))
                removeNow = true;
            else
                g_subclassedShowDesktop.insert(hWnd);
        }
        if (removeNow)
            WindhawkUtils::RemoveWindowSubclassFromAnyThread(hWnd, ShowDesktopSubclassProc);
    }
}

static void SubclassTaskListIfNew(HWND hList);

static void SubclassTrayHierarchy(HWND hTray)
{
    if (g_unloading.load(std::memory_order_acquire) || !hTray || !IsWindow(hTray) || !IsWindowOfCurrentProcess(hTray))
        return;
    if (HWND hNotify = FindWindowExW(hTray, nullptr, L"TrayNotifyWnd", nullptr))
    {
        SubclassLayoutWindowIfNew(hNotify, LayoutRole::TrayNotify);
        if (HWND hClock = FindWindowExW(hNotify, nullptr, L"TrayClockWClass", nullptr))
            SubclassLayoutWindowIfNew(hClock, LayoutRole::TrayClock);
        if (HWND hShow = FindWindowExW(hNotify, nullptr, L"TrayShowDesktopButtonWClass", nullptr))
            SubclassShowDesktopIfNew(hShow);
        if (HWND hChevron = FindWindowExW(hNotify, nullptr, L"Button", nullptr))
            SubclassChevronIfNew(hChevron);
    }
    if (HWND hReBar = FindWindowExW(hTray, nullptr, L"ReBarWindow32", nullptr))
    {
        SubclassLayoutWindowIfNew(hReBar, LayoutRole::ShrinkForShowDesktop);
        if (HWND hSw = FindWindowExW(hReBar, nullptr, L"MSTaskSwWClass", nullptr))
        {
            SubclassLayoutWindowIfNew(hSw, LayoutRole::ShrinkForShowDesktop);
            if (HWND hList = FindWindowExW(hSw, nullptr, L"MSTaskListWClass", nullptr))
                SubclassTaskListIfNew(hList);
        }
    }
    if (HWND hWorker = FindWindowExW(hTray, nullptr, L"WorkerW", nullptr))
    {
        if (HWND hList = FindWindowExW(hWorker, nullptr, L"MSTaskListWClass", nullptr))
            SubclassTaskListIfNew(hList);
    }
}

static bool PaintAeroThumbnailRimOnly(HDC hdc, int w, int h, int dpi);

static void HidePreviewRim()
{
    HWND hRim = nullptr;
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        hRim = g_previewRimWnd;
        g_previewRimOwnerOverlay = nullptr;
    }
    if (hRim && IsWindow(hRim))
    {
        KillTimer(hRim, kPreviewRimTimerId);
        ShowWindow(hRim, SW_HIDE);
    }
}

static LRESULT CALLBACK WinMimPreviewRimProc(HWND hWnd, UINT uMsg, WPARAM wParam, LPARAM lParam)
{
    switch (uMsg)
    {
        case kWinMimDestroyPreviewRimMsg:
            KillTimer(hWnd, kPreviewRimTimerId);
            DestroyWindow(hWnd);
            return 1;
        case WM_MOUSEACTIVATE:
            return MA_NOACTIVATE;
        case WM_NCHITTEST:
            return HTTRANSPARENT;
        case WM_TIMER:
            if (wParam == kPreviewRimTimerId)
            {
                HWND owner = nullptr;
                {
                    std::lock_guard<std::mutex> lock(g_stateMutex);
                    owner = g_previewRimOwnerOverlay;
                }
                if (g_unloading.load(std::memory_order_acquire) || !owner || !IsWindow(owner) || !IsWindowVisible(owner))
                {
                    KillTimer(hWnd, kPreviewRimTimerId);
                    ShowWindow(hWnd, SW_HIDE);
                }
            }
            return 0;
        case WM_DESTROY:
            KillTimer(hWnd, kPreviewRimTimerId);
            return 0;
    }
    return DefWindowProcW(hWnd, uMsg, wParam, lParam);
}

static int ApplyRoundedRegionToRect(HWND hWnd, const RECT& rcRelCard, int dpi)
{
    if (g_unloading.load(std::memory_order_acquire) || !hWnd || !IsWindow(hWnd))
        return -1;
    const int w = rcRelCard.right - rcRelCard.left;
    const int h = rcRelCard.bottom - rcRelCard.top;
    if (w < 24 || h < 24)
        return -1;

    bool needRegion = true;
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        auto& st = g_overlayRegions[hWnd];
        if (!st.origRegionSaved)
        {
            HRGN saved = CreateRectRgn(0, 0, 0, 0);
            int rtype = saved ? GetWindowRgn(hWnd, saved) : ERROR;
            if (rtype == SIMPLEREGION || rtype == COMPLEXREGION)
            {
                st.hadOrigRegion = true;
                st.origRegion = saved;
            }
            else
            {
                if (saved) DeleteObject(saved);
                st.hadOrigRegion = false;
                st.origRegion = nullptr;
            }
            st.origRegionSaved = true;
        }
        else if (st.regionApplied && EqualRect(&st.lastCard, &rcRelCard))
        {
            needRegion = false;
        }
    }
    if (!needRegion)
        return 1;

    const int r = MulDiv(6, dpi, 96);
    int rgnRet = 0;
    if (HRGN rgn = CreateRoundRectRgn(
        rcRelCard.left, rcRelCard.top, rcRelCard.right + 1, rcRelCard.bottom + 1, r * 2, r * 2))
    {
        rgnRet = SetWindowRgn(hWnd, rgn, TRUE);
        if (rgnRet != 0)
        {
            std::lock_guard<std::mutex> lock(g_stateMutex);
            auto& st = g_overlayRegions[hWnd];
            st.regionApplied = true;
            st.lastCard = rcRelCard;
            st.lastW = w;
            st.lastH = h;
        }
        else
        {
            DeleteObject(rgn);
        }
    }
    return rgnRet;
}

static HWND FindSameProcessVisibleWindowByClass(const wchar_t* className)
{
    DWORD curPid = GetCurrentProcessId();
    HWND hWnd = nullptr;
    while ((hWnd = FindWindowExW(nullptr, hWnd, className, nullptr)))
    {
        DWORD pid = 0;
        GetWindowThreadProcessId(hWnd, &pid);
        if (pid == curPid && IsWindowVisible(hWnd))
            return hWnd;
    }
    return nullptr;
}

static void UpdatePreviewRimWindow(HWND hOverlay, const RECT& rcOverlay, int dpi)
{
    if (g_unloading.load(std::memory_order_acquire) || !g_previewRimClassRegistered || !hOverlay || !IsWindow(hOverlay))
        return;
    if (GetWindowThreadProcessId(hOverlay, nullptr) != GetCurrentThreadId())
        return;

    RECT rcCard{}, rcWin{};
    int padX = 0, padTop = 0, padBottom = 0;
    WinMimComputePreviewRimBounds(rcOverlay, dpi, rcCard, rcWin, padX, padTop, padBottom);
    const int rimX = rcWin.left;
    const int rimY = rcWin.top;
    const int rimW = rcWin.right - rcWin.left;
    const int rimH = rcWin.bottom - rcWin.top;
    const int expandL = rcOverlay.left - rcCard.left;
    const int expandR = rcCard.right - rcOverlay.right;
    const int expandT = rcOverlay.top - rcCard.top;
    if (rimW < 24 || rimH < 24)
        return;

    HWND hRim = nullptr;
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        hRim = g_previewRimWnd;
    }
    if (!hRim || !IsWindow(hRim))
    {
        hRim = CreateWindowExW_orig(
            WS_EX_LAYERED | WS_EX_TRANSPARENT | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TOPMOST,
            kPreviewRimClassName, L"", WS_POPUP,
            rimX, rimY, rimW, rimH, nullptr, nullptr, GetModuleHandleW(nullptr), nullptr);
        if (!hRim)
            return;
        std::lock_guard<std::mutex> lock(g_stateMutex);
        g_previewRimWnd = hRim;
    }
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        g_previewRimOwnerOverlay = hOverlay;
    }

    HDC screenDC = GetDC(nullptr);
    if (!screenDC)
        return;
    HDC memDC = CreateCompatibleDC(screenDC);
    if (!memDC)
    {
        ReleaseDC(nullptr, screenDC);
        return;
    }
    BITMAPINFO bmi{};
    bmi.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
    bmi.bmiHeader.biWidth = rimW;
    bmi.bmiHeader.biHeight = -rimH;
    bmi.bmiHeader.biPlanes = 1;
    bmi.bmiHeader.biBitCount = 32;
    bmi.bmiHeader.biCompression = BI_RGB;
    void* bits = nullptr;
    HBITMAP dib = CreateDIBSection(screenDC, &bmi, DIB_RGB_COLORS, &bits, nullptr, 0);
    if (dib && bits)
    {
        WinMimRenderAeroPreviewRimPixels(
            static_cast<DWORD*>(bits), rimW, rimH, padX, padTop, padBottom, dpi, expandL, expandR, expandT);
        HGDIOBJ oldBmp = SelectObject(memDC, dib);
        POINT ptDst{ rimX, rimY };
        SIZE szWnd{ rimW, rimH };
        POINT ptSrc{ 0, 0 };
        BLENDFUNCTION bf{ AC_SRC_OVER, 0, 255, AC_SRC_ALPHA };
        UpdateLayeredWindow(hRim, screenDC, &ptDst, &szWnd, memDC, &ptSrc, 0, &bf, ULW_ALPHA);
        SelectObject(memDC, oldBmp);
        ShowWindow(hRim, SW_SHOWNOACTIVATE);
        SetWindowPos(hRim, HWND_TOPMOST, rimX, rimY, rimW, rimH, SWP_NOACTIVATE | SWP_SHOWWINDOW);
        SetTimer(hRim, kPreviewRimTimerId, 250, nullptr);
    }
    if (dib) DeleteObject(dib);
    DeleteDC(memDC);
    ReleaseDC(nullptr, screenDC);
}

static void SyncPairedThumbnailAndRim(HWND hOverlay)
{
    if (g_unloading.load(std::memory_order_acquire) || !hOverlay || !IsWindow(hOverlay) || !IsWindowVisible(hOverlay))
        return;
    RECT rcOverlay{};
    HMONITOR hm = MonitorFromWindow(hOverlay, MONITOR_DEFAULTTONEAREST);
    MONITORINFO mi{ sizeof(mi) };
    if (!GetWindowRect(hOverlay, &rcOverlay) || !hm || !GetMonitorInfoW(hm, &mi)
        || !WinMimIsEligibleThumbnailBlurRect(rcOverlay, mi.rcMonitor))
        return;

    const int dpi = static_cast<int>(GetWindowDpiSafe(hOverlay));
    HWND hThumb = FindSameProcessVisibleWindowByClass(L"TaskListThumbnailWnd");
    if (hThumb && IsWindow(hThumb))
    {
        RECT rcThumb{}, rcRgn{};
        int rgnType = GetWindowRgnBox(hThumb, &rcRgn);
        if ((rgnType == SIMPLEREGION || rgnType == COMPLEXREGION) && GetWindowRect(hThumb, &rcThumb))
        {
            int thumbNewY = rcThumb.top;
            RECT relCard{};
            if (WinMimComputePairedThumbShift(rcOverlay, rcThumb, rcRgn, mi.rcMonitor, mi.rcWork, dpi, thumbNewY, relCard))
            {
                if (thumbNewY != rcThumb.top)
                {
                    SetWindowPos(hThumb, nullptr, rcThumb.left, thumbNewY, 0, 0,
                        SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                }
                ApplyRoundedRegionToRect(hThumb, relCard, dpi);
            }
        }
    }
    UpdatePreviewRimWindow(hOverlay, rcOverlay, dpi);
}

static void ApplyOverlayRoundedRegion(HWND hWnd)
{
    if (g_unloading.load(std::memory_order_acquire) || !hWnd || !IsWindow(hWnd) || !IsCompositionLightTargetClass(hWnd))
        return;
    RECT rc{};
    if (!GetWindowRect(hWnd, &rc))
        return;
    HMONITOR hm = MonitorFromWindow(hWnd, MONITOR_DEFAULTTONEAREST);
    MONITORINFO mi{ sizeof(mi) };
    if (!hm || !GetMonitorInfoW(hm, &mi) || !WinMimIsEligibleThumbnailBlurRect(rc, mi.rcMonitor))
        return;

    const int w = rc.right - rc.left;
    const int h = rc.bottom - rc.top;
    const int dpi = static_cast<int>(GetWindowDpiSafe(hWnd));
    const RECT rcRel{ 0, 0, w, h };
    // Never force acrylic blur onto layered TaskListOverlayWnd (blurs title & thumbnail behind it).
    const int rgnRet = ApplyRoundedRegionToRect(hWnd, rcRel, dpi);

    bool needLog = false;
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        auto& st = g_overlayRegions[hWnd];
        if (st.lastLoggedW != w || st.lastLoggedH != h)
        {
            st.lastLoggedW = w;
            st.lastLoggedH = h;
            needLog = true;
        }
    }
    if (needLog)
    {
        Wh_Log(L"OverlayApply hwnd=0x%p rect=(%ld,%ld,%ld,%ld) rgnRet=%d style=0x%lX exStyle=0x%lX tid=%lu",
            hWnd, rc.left, rc.top, rc.right, rc.bottom, rgnRet,
            static_cast<unsigned long>(GetWindowLongPtrW(hWnd, GWL_STYLE)),
            static_cast<unsigned long>(GetWindowLongPtrW(hWnd, GWL_EXSTYLE)),
            GetCurrentThreadId());
    }
    // Never mutate class-wide GCL_STYLE (CS_DROPSHADOW) on Explorer's shared overlay window class.
}

static LRESULT CALLBACK TaskListThumbnailSubclassProc(HWND hWnd, UINT uMsg, WPARAM wParam, LPARAM lParam, DWORD_PTR)
{
    if (uMsg == kWinMimOverlaySyncMsg && !g_unloading)
    {
        ApplyOverlayRoundedRegion(hWnd);
        SetWindowPos(hWnd, nullptr, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
        SyncPairedThumbnailAndRim(hWnd);
        InvalidateRect(hWnd, nullptr, TRUE);
        return 0;
    }
    if (uMsg == WM_WINDOWPOSCHANGING && !g_unloading)
    {
        auto* wp = reinterpret_cast<WINDOWPOS*>(lParam);
        if (wp)
        {
            HMONITOR hm = MonitorFromWindow(hWnd, MONITOR_DEFAULTTONEAREST);
            MONITORINFO mi{ sizeof(mi) };
            if (hm && GetMonitorInfoW(hm, &mi))
            {
                RECT rcCur{};
                const bool hasCur = (GetWindowRect(hWnd, &rcCur) != FALSE);
                const int dpi = static_cast<int>(GetWindowDpiSafe(hWnd));
                WinMimAdjustThumbnailFlyoutPos(*wp, mi.rcWork, rcCur, hasCur, dpi);
            }
        }
    }
    else if (uMsg == WM_SHOWWINDOW && !g_unloading)
    {
        LRESULT lr = DefSubclassProc(hWnd, uMsg, wParam, lParam);
        if (wParam != 0)
        {
            ApplyOverlayRoundedRegion(hWnd);
            SetWindowPos(hWnd, nullptr, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
            SyncPairedThumbnailAndRim(hWnd);
        }
        else
        {
            HidePreviewRim();
        }
        return lr;
    }
    else if (uMsg == WM_WINDOWPOSCHANGED && !g_unloading)
    {
        LRESULT lr = DefSubclassProc(hWnd, uMsg, wParam, lParam);
        auto* wp = reinterpret_cast<WINDOWPOS*>(lParam);
        if (wp && (!(wp->flags & SWP_NOSIZE) || (wp->flags & SWP_SHOWWINDOW) || !(wp->flags & SWP_NOMOVE)))
        {
            ApplyOverlayRoundedRegion(hWnd);
            if (IsWindowVisible(hWnd))
                SyncPairedThumbnailAndRim(hWnd);
            else if (wp->flags & SWP_HIDEWINDOW)
                HidePreviewRim();
        }
        return lr;
    }
    else if (uMsg == WM_SIZE && !g_unloading)
    {
        LRESULT lr = DefSubclassProc(hWnd, uMsg, wParam, lParam);
        ApplyOverlayRoundedRegion(hWnd);
        if (IsWindowVisible(hWnd))
            SyncPairedThumbnailAndRim(hWnd);
        return lr;
    }
    else if (uMsg == WM_PAINT && !g_unloading)
    {
        // Paint Aero rim inside the active BeginPaint/EndPaint DC (via EndPaint_hook), never post-WM_PAINT GetDC.
        HWND prev = tl_paintingOverlay;
        tl_paintingOverlay = hWnd;
        LRESULT lr = DefSubclassProc(hWnd, uMsg, wParam, lParam);
        tl_paintingOverlay = prev;
        return lr;
    }
    else if (uMsg == WM_PRINTCLIENT && !g_unloading)
    {
        LRESULT lr = DefSubclassProc(hWnd, uMsg, wParam, lParam);
        RECT rcWnd{}, rcClient{};
        HMONITOR hm = MonitorFromWindow(hWnd, MONITOR_DEFAULTTONEAREST);
        MONITORINFO mi{ sizeof(mi) };
        if (hm && GetMonitorInfoW(hm, &mi) && GetWindowRect(hWnd, &rcWnd) &&
            WinMimIsEligibleThumbnailBlurRect(rcWnd, mi.rcMonitor) && GetClientRect(hWnd, &rcClient))
        {
            PaintAeroThumbnailRimOnly(reinterpret_cast<HDC>(wParam),
                rcClient.right - rcClient.left, rcClient.bottom - rcClient.top,
                static_cast<int>(GetWindowDpiSafe(hWnd)));
        }
        return lr;
    }
    else if (uMsg == WM_NCDESTROY)
    {
        HRGN oldRgn = nullptr;
        {
            std::lock_guard<std::mutex> lock(g_stateMutex);
            g_subclassedThumbnails.erase(hWnd);
            auto it = g_overlayRegions.find(hWnd);
            if (it != g_overlayRegions.end())
            {
                oldRgn = it->second.origRegion;
                g_overlayRegions.erase(it);
            }
        }
        if (oldRgn)
            DeleteObject(oldRgn);
    }
    return DefSubclassProc(hWnd, uMsg, wParam, lParam);
}

static void SubclassThumbnailWindowIfNew(HWND hWnd)
{
    if (g_unloading.load(std::memory_order_acquire) || !hWnd || !IsWindow(hWnd) || !IsWindowOfCurrentProcess(hWnd))
        return;
    if (!IsCompositionLightTargetClass(hWnd))
        return;
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        if (g_unloading.load(std::memory_order_acquire) || g_subclassedThumbnails.find(hWnd) != g_subclassedThumbnails.end())
            return;
    }
    BOOL ok = WindhawkUtils::SetWindowSubclassFromAnyThread(hWnd, TaskListThumbnailSubclassProc, 0);
    Wh_Log(L"SubclassThumbnailWindowIfNew hwnd=0x%p ok=%d tid=%lu", hWnd, ok ? 1 : 0, GetCurrentThreadId());
    if (ok)
    {
        bool removeNow = false;
        {
            std::lock_guard<std::mutex> lock(g_stateMutex);
            if (g_unloading.load(std::memory_order_acquire))
                removeNow = true;
            else
                g_subclassedThumbnails.insert(hWnd);
        }
        if (removeNow)
        {
            WindhawkUtils::RemoveWindowSubclassFromAnyThread(hWnd, TaskListThumbnailSubclassProc);
        }
        else if (IsWindowVisible(hWnd))
        {
            PostMessageW(hWnd, kWinMimOverlaySyncMsg, 0, 0);
        }
    }
}

static void SubclassAllTrayHierarchies()
{
    if (g_unloading.load(std::memory_order_acquire))
        return;
    DWORD curPid = GetCurrentProcessId();
    HWND hMain = FindWindowW(L"Shell_TrayWnd", nullptr);
    if (hMain)
    {
        DWORD pid = 0;
        GetWindowThreadProcessId(hMain, &pid);
        if (pid == curPid)
            SubclassTrayHierarchy(hMain);
    }
    HWND hSec = nullptr;
    while ((hSec = FindWindowExW(nullptr, hSec, L"Shell_SecondaryTrayWnd", nullptr)))
    {
        DWORD pid = 0;
        GetWindowThreadProcessId(hSec, &pid);
        if (pid == curPid)
            SubclassTrayHierarchy(hSec);
    }
}

static HWND GetPrimaryTaskListFallback()
{
    HWND hMain = FindWindowW(L"Shell_TrayWnd", nullptr);
    return hMain ? FindTaskListForTray(hMain) : nullptr;
}

static void SubclassTaskListIfNew(HWND hList)
{
    if (g_unloading.load(std::memory_order_acquire) || !hList || !IsWindow(hList) || !IsWindowOfCurrentProcess(hList))
        return;

    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        if (g_unloading.load(std::memory_order_acquire) || g_subclassedTaskLists.find(hList) != g_subclassedTaskLists.end())
            return;
    }

    if (WindhawkUtils::SetWindowSubclassFromAnyThread(hList, TaskListSubclassProc, 0))
    {
        bool removeNow = false;
        {
            std::lock_guard<std::mutex> lock(g_stateMutex);
            if (g_unloading.load(std::memory_order_acquire))
                removeNow = true;
            else
                g_subclassedTaskLists.insert(hList);
        }
        if (removeNow)
            WindhawkUtils::RemoveWindowSubclassFromAnyThread(hList, TaskListSubclassProc);
    }
}

static void OnWindowCreated(HWND hWnd, LPCWSTR lpClassName, HWND hWndParent, const wchar_t* apiName)
{
    wchar_t cls[64]{};
    if (!g_unloading && hWnd && GetClassNameW(hWnd, cls, ARRAYSIZE(cls)))
    {
        if (_wcsicmp(cls, L"MSTaskListWClass") == 0)
            SubclassTaskListIfNew(hWnd);
        else if (_wcsicmp(cls, L"TrayNotifyWnd") == 0)
            SubclassLayoutWindowIfNew(hWnd, LayoutRole::TrayNotify);
        else if (_wcsicmp(cls, L"TrayClockWClass") == 0)
            SubclassLayoutWindowIfNew(hWnd, LayoutRole::TrayClock);
        else if (_wcsicmp(cls, L"TrayShowDesktopButtonWClass") == 0)
            SubclassShowDesktopIfNew(hWnd);
        else if (_wcsicmp(cls, L"MSTaskSwWClass") == 0)
            SubclassLayoutWindowIfNew(hWnd, LayoutRole::ShrinkForShowDesktop);
        else if (_wcsicmp(cls, L"ReBarWindow32") == 0 && hWndParent)
        {
            wchar_t pCls[40]{};
            if (GetClassNameW(hWndParent, pCls, ARRAYSIZE(pCls)) &&
                (_wcsicmp(pCls, L"Shell_TrayWnd") == 0 || _wcsicmp(pCls, L"Shell_SecondaryTrayWnd") == 0))
                SubclassLayoutWindowIfNew(hWnd, LayoutRole::ShrinkForShowDesktop);
        }
        else if (_wcsicmp(cls, L"NotifyIconOverflowWindow") == 0)
            ApplyAeroPopupFrame(hWnd);
        else if (_wcsicmp(cls, L"TaskListOverlayWnd") == 0)
        {
            Wh_Log(L"%s TaskListOverlayWnd hwnd=0x%p tid=%lu isAtom=%d",
                apiName, hWnd, GetCurrentThreadId(), ((ULONG_PTR)lpClassName <= 0xFFFF) ? 1 : 0);
            ApplyLightFlyoutAttributes(hWnd);
            SubclassThumbnailWindowIfNew(hWnd);
        }
        else if (_wcsicmp(cls, L"LauncherTipWnd") == 0)
            ApplyLightFlyoutAttributes(hWnd);
    }
}

static HWND WINAPI CreateWindowExW_hook(
    DWORD dwExStyle, LPCWSTR lpClassName, LPCWSTR lpWindowName, DWORD dwStyle,
    int X, int Y, int nWidth, int nHeight, HWND hWndParent, HMENU hMenu, HINSTANCE hInstance, LPVOID lpParam)
{
    HWND hWnd = CreateWindowExW_orig(dwExStyle, lpClassName, lpWindowName, dwStyle, X, Y, nWidth, nHeight, hWndParent, hMenu, hInstance, lpParam);
    DWORD lastErr = GetLastError();
    OnWindowCreated(hWnd, lpClassName, hWndParent, L"CreateWindowExW");
    SetLastError(lastErr);
    return hWnd;
}

static HWND WINAPI CreateWindowInBand_hook(
    DWORD dwExStyle, LPCWSTR lpClassName, LPCWSTR lpWindowName, DWORD dwStyle,
    int X, int Y, int nWidth, int nHeight, HWND hWndParent, HMENU hMenu, HINSTANCE hInstance, LPVOID lpParam, DWORD dwBand)
{
    HWND hWnd = CreateWindowInBand_orig(dwExStyle, lpClassName, lpWindowName, dwStyle, X, Y, nWidth, nHeight, hWndParent, hMenu, hInstance, lpParam, dwBand);
    DWORD lastErr = GetLastError();
    OnWindowCreated(hWnd, lpClassName, hWndParent, L"CreateWindowInBand");
    SetLastError(lastErr);
    return hWnd;
}

static HWND WINAPI CreateWindowInBandEx_hook(
    DWORD dwExStyle, LPCWSTR lpClassName, LPCWSTR lpWindowName, DWORD dwStyle,
    int X, int Y, int nWidth, int nHeight, HWND hWndParent, HMENU hMenu, HINSTANCE hInstance, LPVOID lpParam, DWORD dwBand, DWORD dwTypeFlags)
{
    HWND hWnd = CreateWindowInBandEx_orig(dwExStyle, lpClassName, lpWindowName, dwStyle, X, Y, nWidth, nHeight, hWndParent, hMenu, hInstance, lpParam, dwBand, dwTypeFlags);
    DWORD lastErr = GetLastError();
    OnWindowCreated(hWnd, lpClassName, hWndParent, L"CreateWindowInBandEx");
    SetLastError(lastErr);
    return hWnd;
}

static void CALLBACK OverlayWinEventProc(
    HWINEVENTHOOK, DWORD event, HWND hWnd, LONG idObject, LONG idChild, DWORD, DWORD)
{
    if (g_unloading.load(std::memory_order_acquire) || tl_inOverlayEvent)
        return;
    if (idObject != OBJID_WINDOW || idChild != CHILDID_SELF || !hWnd || !IsWindow(hWnd))
        return;
    if (event != EVENT_OBJECT_CREATE && event != EVENT_OBJECT_DESTROY
        && event != EVENT_OBJECT_SHOW && event != EVENT_OBJECT_HIDE
        && event != EVENT_OBJECT_LOCATIONCHANGE)
        return;

    if (IsCompositionLightTargetClass(hWnd))
    {
        tl_inOverlayEvent = true;
        if (event == EVENT_OBJECT_HIDE || event == EVENT_OBJECT_DESTROY)
        {
            HidePreviewRim();
        }
        else
        {
            ApplyLightFlyoutAttributes(hWnd);
            SubclassThumbnailWindowIfNew(hWnd);
            if (IsWindowVisible(hWnd))
            {
                RECT rc{};
                HMONITOR hm = MonitorFromWindow(hWnd, MONITOR_DEFAULTTONEAREST);
                MONITORINFO mi{ sizeof(mi) };
                if (GetWindowRect(hWnd, &rc) && hm && GetMonitorInfoW(hm, &mi) && WinMimIsEligibleThumbnailBlurRect(rc, mi.rcMonitor))
                {
                    ApplyOverlayRoundedRegion(hWnd);
                    const int dpi = static_cast<int>(GetWindowDpiSafe(hWnd));
                    const int gap = MulDiv(8, dpi, 96);
                    const int edgeTol = MulDiv(4, dpi, 96);
                    const int h = rc.bottom - rc.top;
                    if (h > 0 && std::abs(rc.bottom - mi.rcWork.bottom) <= edgeTol)
                    {
                        const int ny = mi.rcWork.bottom - gap - h;
                        SetWindowPos(hWnd, nullptr, rc.left, ny, 0, 0, SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
                    }
                    SyncPairedThumbnailAndRim(hWnd);
                }
            }
        }
        tl_inOverlayEvent = false;
        return;
    }

    if (event == EVENT_OBJECT_SHOW || event == EVENT_OBJECT_LOCATIONCHANGE)
    {
        wchar_t cls[64]{};
        if (GetClassNameW(hWnd, cls, ARRAYSIZE(cls)) && _wcsicmp(cls, L"TaskListThumbnailWnd") == 0)
        {
            if (HWND hOverlay = FindSameProcessVisibleWindowByClass(L"TaskListOverlayWnd"))
            {
                tl_inOverlayEvent = true;
                SyncPairedThumbnailAndRim(hOverlay);
                tl_inOverlayEvent = false;
            }
        }
    }
}

static void EnsureOverlayWinEventHook(HWND hTray)
{
    if (g_unloading.load(std::memory_order_acquire) || !hTray || !IsWindow(hTray))
        return;
    if (GetWindowThreadProcessId(hTray, nullptr) != GetCurrentThreadId())
        return;
    if (!g_overlayEventHook)
    {
        HWINEVENTHOOK hook = SetWinEventHook(
            EVENT_OBJECT_CREATE, EVENT_OBJECT_LOCATIONCHANGE,
            nullptr, OverlayWinEventProc, GetCurrentProcessId(), 0, WINEVENT_OUTOFCONTEXT);
        if (hook)
        {
            g_overlayEventHook = hook;
            g_overlayEventHookTid = GetCurrentThreadId();
            Wh_Log(L"OverlayWinEventHook installed tid=%lu", g_overlayEventHookTid);
        }
        else
        {
            Wh_Log(L"OverlayWinEventHook FAILED err=%lu tid=%lu", GetLastError(), GetCurrentThreadId());
        }
    }
}

struct WinMimRgba
{
    BYTE r, g, b, a;
};

static inline void SetPremulPixel(DWORD* pixels, int stride, int w, int h, int x, int y, BYTE r, BYTE g, BYTE b, BYTE a)
{
    if (x < 0 || y < 0 || x >= w || y >= h)
        return;
    const BYTE pr = static_cast<BYTE>((r * a + 127) / 255);
    const BYTE pg = static_cast<BYTE>((g * a + 127) / 255);
    const BYTE pb = static_cast<BYTE>((b * a + 127) / 255);
    pixels[y * stride + x] = (static_cast<DWORD>(a) << 24) | (static_cast<DWORD>(pr) << 16) | (static_cast<DWORD>(pg) << 8) | pb;
}

static inline BYTE LerpByte(BYTE a, BYTE b, int num, int den)
{
    if (den <= 0)
        return a;
    return static_cast<BYTE>(a + ((static_cast<int>(b) - static_cast<int>(a)) * num) / den);
}

static bool IsInsideRoundedRect(int x, int y, int x0, int y0, int x1, int y1, int corner)
{
    if (x < x0 || x >= x1 || y < y0 || y >= y1)
        return false;
    if (corner <= 1)
        return true;
    const bool tl = (x == x0 && y == y0);
    const bool tr = (x == x1 - 1 && y == y0);
    const bool bl = (x == x0 && y == y1 - 1);
    const bool br = (x == x1 - 1 && y == y1 - 1);
    if (tl || tr || bl || br)
        return false;
    return true;
}

static void DrawAeroGlassCard(DWORD* pixels, int w, int h, int x0, int y0, int x1, int y1, WinMimButtonVisualState state, bool backTabOnly)
{
    if (x1 - x0 < 6 || y1 - y0 < 8)
        return;

    WinMimRgba outerBorder{ 10, 22, 34, 155 };
    WinMimRgba innerTop{ 255, 255, 255, 170 };
    WinMimRgba innerSide{ 255, 255, 255, 118 };
    WinMimRgba innerBottom{ 255, 255, 255, 96 };
    WinMimRgba topStart{ 238, 249, 255, 78 };
    WinMimRgba topEnd{ 205, 232, 249, 32 };
    WinMimRgba botStart{ 165, 212, 244, 24 };
    WinMimRgba botEnd{ 192, 228, 252, 48 };

    switch (state)
    {
        case WinMimButtonVisualState::PinnedNormal:
            return;
        case WinMimButtonVisualState::PinnedHot:
            outerBorder = { 18, 42, 68, 95 };
            innerTop = { 255, 255, 255, 155 };
            innerSide = { 255, 255, 255, 95 };
            innerBottom = { 255, 255, 255, 70 };
            topStart = { 242, 251, 255, 115 };
            topEnd = { 210, 238, 255, 58 };
            botStart = { 170, 218, 248, 36 };
            botEnd = { 205, 236, 255, 62 };
            break;
        case WinMimButtonVisualState::PinnedPressed:
            outerBorder = { 10, 26, 42, 130 };
            innerTop = { 220, 240, 255, 115 };
            innerSide = { 220, 240, 255, 80 };
            innerBottom = { 220, 240, 255, 60 };
            topStart = { 150, 198, 232, 72 };
            topEnd = { 120, 178, 220, 48 };
            botStart = { 110, 168, 214, 38 };
            botEnd = { 145, 200, 236, 56 };
            break;
        case WinMimButtonVisualState::RunningNormal:
            break;
        case WinMimButtonVisualState::RunningHot:
            outerBorder = { 12, 26, 40, 175 };
            innerTop = { 255, 255, 255, 215 };
            innerSide = { 255, 255, 255, 165 };
            innerBottom = { 255, 255, 255, 138 };
            topStart = { 245, 252, 255, 152 };
            topEnd = { 215, 239, 255, 92 };
            botStart = { 178, 222, 249, 64 };
            botEnd = { 212, 240, 255, 92 };
            break;
        case WinMimButtonVisualState::RunningPressed:
            outerBorder = { 8, 20, 32, 195 };
            innerTop = { 210, 235, 252, 150 };
            innerSide = { 210, 235, 252, 120 };
            innerBottom = { 210, 235, 252, 95 };
            topStart = { 175, 216, 244, 118 };
            topEnd = { 140, 194, 230, 82 };
            botStart = { 128, 184, 224, 72 };
            botEnd = { 165, 214, 246, 94 };
            break;
        case WinMimButtonVisualState::ActiveNormal:
            // Calibrated against Win7-audit-notepad active tile (x=245..304): dark outer rim, crisp white inner bevel, bright glass sheen.
            outerBorder = { 10, 20, 30, 195 };
            innerTop = { 255, 255, 255, 238 };
            innerSide = { 255, 255, 255, 215 };
            innerBottom = { 255, 255, 255, 196 };
            topStart = { 244, 251, 255, 196 };
            topEnd = { 210, 236, 252, 134 };
            botStart = { 162, 212, 242, 94 };
            botEnd = { 194, 230, 250, 118 };
            break;
        case WinMimButtonVisualState::ActiveHot:
            outerBorder = { 10, 22, 34, 210 };
            innerTop = { 255, 255, 255, 250 };
            innerSide = { 255, 255, 255, 232 };
            innerBottom = { 255, 255, 255, 214 };
            topStart = { 252, 254, 255, 218 };
            topEnd = { 222, 243, 255, 158 };
            botStart = { 180, 226, 250, 118 };
            botEnd = { 214, 242, 255, 144 };
            break;
        case WinMimButtonVisualState::ActivePressed:
            outerBorder = { 8, 18, 28, 220 };
            innerTop = { 225, 244, 255, 195 };
            innerSide = { 225, 244, 255, 170 };
            innerBottom = { 225, 244, 255, 150 };
            topStart = { 190, 226, 248, 162 };
            topEnd = { 155, 206, 238, 120 };
            botStart = { 142, 196, 232, 108 };
            botEnd = { 180, 224, 248, 130 };
            break;
    }

    const int midY = y0 + ((y1 - y0) * 46) / 100;
    const int startX = backTabOnly ? (x1 - 4) : x0;
    for (int y = y0; y < y1; ++y)
    {
        for (int x = startX; x < x1; ++x)
        {
            if (!IsInsideRoundedRect(x, y, x0, y0, x1, y1, 2))
                continue;
            const bool isOuter = (x == x0 || x == x1 - 1 || y == y0 || y == y1 - 1);
            if (isOuter)
            {
                SetPremulPixel(pixels, w, w, h, x, y, outerBorder.r, outerBorder.g, outerBorder.b, outerBorder.a);
                continue;
            }
            const bool isInnerTop = (y == y0 + 1);
            const bool isInnerBot = (y == y1 - 2);
            const bool isInnerSide = (x == x0 + 1 || x == x1 - 2);
            if (isInnerTop)
            {
                SetPremulPixel(pixels, w, w, h, x, y, innerTop.r, innerTop.g, innerTop.b, innerTop.a);
                continue;
            }
            if (isInnerBot)
            {
                SetPremulPixel(pixels, w, w, h, x, y, innerBottom.r, innerBottom.g, innerBottom.b, innerBottom.a);
                continue;
            }
            if (isInnerSide)
            {
                SetPremulPixel(pixels, w, w, h, x, y, innerSide.r, innerSide.g, innerSide.b, innerSide.a);
                continue;
            }

            if (y < midY)
            {
                const int den = midY - (y0 + 2);
                const int num = y - (y0 + 2);
                SetPremulPixel(pixels, w, w, h, x, y,
                    LerpByte(topStart.r, topEnd.r, num, den),
                    LerpByte(topStart.g, topEnd.g, num, den),
                    LerpByte(topStart.b, topEnd.b, num, den),
                    LerpByte(topStart.a, topEnd.a, num, den));
            }
            else
            {
                const int den = (y1 - 2) - midY;
                const int num = y - midY;
                SetPremulPixel(pixels, w, w, h, x, y,
                    LerpByte(botStart.r, botEnd.r, num, den),
                    LerpByte(botStart.g, botEnd.g, num, den),
                    LerpByte(botStart.b, botEnd.b, num, den),
                    LerpByte(botStart.a, botEnd.a, num, den));
            }
        }
    }
}

static bool IsInsideSmoothRoundedRect(int x, int y, int w, int h, int radius)
{
    if (x < 0 || y < 0 || x >= w || y >= h)
        return false;
    if (radius <= 0)
        return true;
    int rx = 0, ry = 0;
    if (x < radius) rx = radius - 1 - x;
    else if (x >= w - radius) rx = x - (w - radius);
    if (y < radius) ry = radius - 1 - y;
    else if (y >= h - radius) ry = y - (h - radius);
    if (rx == 0 || ry == 0)
        return true;
    return (rx * rx + ry * ry) <= (radius * radius);
}

static bool PaintAeroThumbnailRimOnly(HDC hdc, int w, int h, int dpi)
{
    if (!g_alphaBlendFn || !hdc || w < 24 || h < 24)
        return false;

    BITMAPINFO bmi{};
    bmi.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
    bmi.bmiHeader.biWidth = w;
    bmi.bmiHeader.biHeight = -h;
    bmi.bmiHeader.biPlanes = 1;
    bmi.bmiHeader.biBitCount = 32;
    bmi.bmiHeader.biCompression = BI_RGB;

    void* bits = nullptr;
    HDC memDC = CreateCompatibleDC(hdc);
    if (!memDC)
        return false;
    HBITMAP dib = CreateDIBSection(hdc, &bmi, DIB_RGB_COLORS, &bits, nullptr, 0);
    if (!dib || !bits)
    {
        if (dib) DeleteObject(dib);
        DeleteDC(memDC);
        return false;
    }

    auto* pixels = static_cast<DWORD*>(bits);
    ZeroMemory(pixels, static_cast<size_t>(w) * static_cast<size_t>(h) * sizeof(DWORD));
    HGDIOBJ oldBmp = SelectObject(memDC, dib);

    const int radius = MulDiv(6, dpi, 96);
    for (int y = 0; y < h; ++y)
    {
        for (int x = 0; x < w; ++x)
        {
            if (!IsInsideSmoothRoundedRect(x, y, w, h, radius))
                continue;
            const bool isOuter =
                !IsInsideSmoothRoundedRect(x - 1, y, w, h, radius)
                || !IsInsideSmoothRoundedRect(x + 1, y, w, h, radius)
                || !IsInsideSmoothRoundedRect(x, y - 1, w, h, radius)
                || !IsInsideSmoothRoundedRect(x, y + 1, w, h, radius);
            if (isOuter)
            {
                SetPremulPixel(pixels, w, w, h, x, y, 0x2A, 0x4E, 0x6E, 235);
                continue;
            }
            const bool isInner =
                !IsInsideSmoothRoundedRect(x - 2, y, w, h, radius)
                || !IsInsideSmoothRoundedRect(x + 2, y, w, h, radius)
                || !IsInsideSmoothRoundedRect(x, y - 2, w, h, radius)
                || !IsInsideSmoothRoundedRect(x, y + 2, w, h, radius);
            if (isInner)
                SetPremulPixel(pixels, w, w, h, x, y, 0xD3, 0xE8, 0xFD, 215);
        }
    }

    BLENDFUNCTION bf{ AC_SRC_OVER, 0, 255, AC_SRC_ALPHA };
    BOOL ok = FALSE;
    {
        OwnPaintGuard guard;
        ok = g_alphaBlendFn(hdc, 0, 0, w, h, memDC, 0, 0, w, h, bf);
    }

    SelectObject(memDC, oldBmp);
    DeleteObject(dib);
    DeleteDC(memDC);
    return ok != FALSE;
}

static bool PaintAeroThumbnailGlassFrame(HDC hdc, LPCRECT pRect)
{
    if (!g_alphaBlendFn || !hdc || !pRect)
        return false;
    const int w = pRect->right - pRect->left;
    const int h = pRect->bottom - pRect->top;
    if (w < 24 || h < 24)
        return false;

    BITMAPINFO bmi{};
    bmi.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
    bmi.bmiHeader.biWidth = w;
    bmi.bmiHeader.biHeight = -h;
    bmi.bmiHeader.biPlanes = 1;
    bmi.bmiHeader.biBitCount = 32;
    bmi.bmiHeader.biCompression = BI_RGB;

    void* bits = nullptr;
    HDC memDC = CreateCompatibleDC(hdc);
    if (!memDC)
        return false;
    HBITMAP dib = CreateDIBSection(hdc, &bmi, DIB_RGB_COLORS, &bits, nullptr, 0);
    if (!dib || !bits)
    {
        if (dib) DeleteObject(dib);
        DeleteDC(memDC);
        return false;
    }

    auto* pixels = static_cast<DWORD*>(bits);
    ZeroMemory(pixels, static_cast<size_t>(w) * static_cast<size_t>(h) * sizeof(DWORD));
    HGDIOBJ oldBmp = SelectObject(memDC, dib);

    constexpr int kRadius = 6;
    const int den = (h > 4) ? (h - 4) : 1;
    for (int y = 0; y < h; ++y)
    {
        for (int x = 0; x < w; ++x)
        {
            if (!IsInsideSmoothRoundedRect(x, y, w, h, kRadius))
                continue;
            const bool isOuter =
                !IsInsideSmoothRoundedRect(x - 1, y, w, h, kRadius)
                || !IsInsideSmoothRoundedRect(x + 1, y, w, h, kRadius)
                || !IsInsideSmoothRoundedRect(x, y - 1, w, h, kRadius)
                || !IsInsideSmoothRoundedRect(x, y + 1, w, h, kRadius);
            if (isOuter)
            {
                // #2A4E6E outer 1px Aero rim
                SetPremulPixel(pixels, w, w, h, x, y, 0x2A, 0x4E, 0x6E, 220);
                continue;
            }
            const bool isInner =
                !IsInsideSmoothRoundedRect(x - 2, y, w, h, kRadius)
                || !IsInsideSmoothRoundedRect(x + 2, y, w, h, kRadius)
                || !IsInsideSmoothRoundedRect(x, y - 2, w, h, kRadius)
                || !IsInsideSmoothRoundedRect(x, y + 2, w, h, kRadius);
            if (isInner)
            {
                // #D3E8FD bright 1px inner bevel
                SetPremulPixel(pixels, w, w, h, x, y, 0xD3, 0xE8, 0xFD, 225);
                continue;
            }
            const int num = (y > 2) ? (y - 2) : 0;
            // Sky-blue Aero glass gradient #8098B0 (alpha 188) -> #ABCEF1 (alpha 198)
            SetPremulPixel(pixels, w, w, h, x, y,
                LerpByte(0x80, 0xAB, num, den),
                LerpByte(0x98, 0xCE, num, den),
                LerpByte(0xB0, 0xF1, num, den),
                LerpByte(188, 198, num, den));
        }
    }

    BLENDFUNCTION bf{ AC_SRC_OVER, 0, 255, AC_SRC_ALPHA };
    BOOL ok = FALSE;
    {
        OwnPaintGuard guard;
        ok = g_alphaBlendFn(hdc, pRect->left, pRect->top, w, h, memDC, 0, 0, w, h, bf);
    }

    SelectObject(memDC, oldBmp);
    DeleteObject(dib);
    DeleteDC(memDC);
    return ok != FALSE;
}

static bool PaintAeroTaskButton(HDC hDC, const RECT& rcBtn, WinMimButtonVisualState state, int numItems, int dpi)
{
    if (state == WinMimButtonVisualState::PinnedNormal)
        return true;
    if (!g_alphaBlendFn)
        return false;

    const int w = rcBtn.right - rcBtn.left;
    const int h = rcBtn.bottom - rcBtn.top;
    if (w < 10 || h < 10)
        return false;

    BITMAPINFO bmi{};
    bmi.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
    bmi.bmiHeader.biWidth = w;
    bmi.bmiHeader.biHeight = -h; // top-down DIB
    bmi.bmiHeader.biPlanes = 1;
    bmi.bmiHeader.biBitCount = 32;
    bmi.bmiHeader.biCompression = BI_RGB;

    void* bits = nullptr;
    HDC memDC = CreateCompatibleDC(hDC);
    if (!memDC)
        return false;
    HBITMAP dib = CreateDIBSection(hDC, &bmi, DIB_RGB_COLORS, &bits, nullptr, 0);
    if (!dib || !bits)
    {
        if (dib) DeleteObject(dib);
        DeleteDC(memDC);
        return false;
    }

    auto* pixels = static_cast<DWORD*>(bits);
    ZeroMemory(pixels, static_cast<size_t>(w) * static_cast<size_t>(h) * sizeof(DWORD));
    HGDIOBJ oldBmp = SelectObject(memDC, dib);

    const int inset = 0;
    const int stackStep = MulDiv(3, dpi, 96);
    if (numItems >= 3 && w > stackStep * 4 + 10)
    {
        DrawAeroGlassCard(pixels, w, h, inset, 0, w - inset, h, WinMimButtonVisualState::RunningNormal, true);
        DrawAeroGlassCard(pixels, w, h, inset, 0, w - inset - stackStep, h, WinMimButtonVisualState::RunningNormal, true);
        DrawAeroGlassCard(pixels, w, h, inset, 0, w - inset - stackStep * 2, h, state, false);
    }
    else if (numItems == 2 && w > stackStep * 2 + 10)
    {
        DrawAeroGlassCard(pixels, w, h, inset, 0, w - inset, h, WinMimButtonVisualState::RunningNormal, true);
        DrawAeroGlassCard(pixels, w, h, inset, 0, w - inset - stackStep, h, state, false);
    }
    else
    {
        DrawAeroGlassCard(pixels, w, h, inset, 0, w - inset, h, state, false);
    }

    BLENDFUNCTION bf{ AC_SRC_OVER, 0, 255, AC_SRC_ALPHA };
    BOOL ok = FALSE;
    {
        OwnPaintGuard guard;
        ok = g_alphaBlendFn(hDC, rcBtn.left, rcBtn.top, w, h, memDC, 0, 0, w, h, bf);
    }

    SelectObject(memDC, oldBmp);
    DeleteObject(dib);
    DeleteDC(memDC);
    return ok != FALSE;
}

static void __cdecl CTaskBtnGroup__DrawBar_hook(void* pThis, HDC hDC, void* pRenderInfo, PBUTTONRENDERINFOSTATES pRenderStates)
{
    if (g_unloading || !pThis || !hDC || !pRenderInfo || !pRenderStates || !IsThemeActive())
    {
        CTaskBtnGroup__DrawBar_orig(pThis, hDC, pRenderInfo, pRenderStates);
        return;
    }

    const RECT rcBtn = *reinterpret_cast<const RECT*>(reinterpret_cast<const char*>(pRenderInfo) + 4);
    if (rcBtn.right <= rcBtn.left || rcBtn.bottom <= rcBtn.top)
        return;

    HWND hList = tl_currentTaskList;
    if (!hList)
        hList = GetPrimaryTaskListFallback();
    HWND hTray = FindParentTray(hList);
    const int dpi = static_cast<int>(GetWindowDpiSafe(hTray));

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

    RECT rcDraw = rcBtn;
    if (!isPinned && IsTrayWindowHorizontal(hTray))
    {
        const int shift = MulDiv(2, dpi, 96);
        rcDraw.left += shift;
        rcDraw.right += shift;
    }

    if (hList)
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        auto& hits = g_taskButtonHits[hList];
        bool updated = false;
        for (auto& existing : hits)
        {
            if (existing.group == pThis)
            {
                existing.rcBtn = rcDraw;
                existing.isPinned = isPinned;
                existing.numItems = numItems;
                existing.isActive = isActive;
                updated = true;
                break;
            }
        }
        if (!updated && hits.size() < 64)
            hits.push_back({ rcDraw, pThis, isPinned, numItems, isActive });
    }

    const auto btnState = WinMimComputeTaskButtonState(isPinned, isActive, isHot, isPressed);
    if (PaintAeroTaskButton(hDC, rcDraw, btnState, numItems, dpi))
        return;

    // Fallback to TaskBand2Composited::TaskBand2 only if AlphaBlend is unavailable.
    HTHEME hTheme = GetTaskBandTheme(hList);
    if (hTheme && (IsThemePartDefined(hTheme, 5, 1) || IsThemePartDefined(hTheme, 5, 0)))
    {
        int partId = 5;
        if (!isPinned && numItems >= 3 && IsThemePartDefined(hTheme, 7, 1))
            partId = 7;
        else if (!isPinned && numItems == 2 && IsThemePartDefined(hTheme, 6, 1))
            partId = 6;
        int stateId = isPinned ? (isPressed ? 10 : (isHot ? 9 : 8))
            : isActive ? (isPressed ? 6 : (isHot ? 5 : 4))
            : (isPressed ? 3 : (isHot ? 2 : 1));
        if (SUCCEEDED(DrawThemeBackground(hTheme, hDC, partId, stateId, &rcBtn, nullptr)))
            return;
    }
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
    hWnd = nullptr;
    while ((hWnd = FindWindowExW(nullptr, hWnd, L"TaskListOverlayWnd", nullptr)))
    {
        ApplyLightFlyoutAttributes(hWnd);
        SubclassThumbnailWindowIfNew(hWnd);
    }
}

static bool QueryPinnedStateViaCom(const std::wstring& path)
{
    if (path.empty())
        return false;
    PIDLIST_ABSOLUTE pidl = ILCreateFromPathW(path.c_str());
    if (!pidl)
        return false;
    HRESULT hrInit = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    const bool needUninit = SUCCEEDED(hrInit);
    bool pinned = false;
    WinMimIPinnedList3* pList = nullptr;
    if (SUCCEEDED(CoCreateInstance(kClsidTaskbandPin, nullptr, CLSCTX_INPROC_SERVER, kIidIPinnedList3, reinterpret_cast<void**>(&pList))) && pList)
    {
        pinned = (pList->IsPinned(pidl) == S_OK);
        pList->Release();
    }
    if (needUninit)
        CoUninitialize();
    ILFree(pidl);
    return pinned;
}

static bool ModifyPinnedStateViaCom(const std::wstring& path, bool pin)
{
    if (path.empty())
        return false;
    PIDLIST_ABSOLUTE pidl = ILCreateFromPathW(path.c_str());
    if (!pidl)
        return false;
    HRESULT hrInit = CoInitializeEx(nullptr, COINIT_APARTMENTTHREADED);
    const bool needUninit = SUCCEEDED(hrInit);
    HRESULT hr = E_FAIL;
    WinMimIPinnedList3* pList = nullptr;
    if (SUCCEEDED(CoCreateInstance(kClsidTaskbandPin, nullptr, CLSCTX_INPROC_SERVER, kIidIPinnedList3, reinterpret_cast<void**>(&pList))) && pList)
    {
        hr = pin ? pList->Modify(nullptr, pidl, kPlmcExplorer) : pList->Modify(pidl, nullptr, kPlmcExplorer);
        pList->Release();
    }
    if (needUninit)
        CoUninitialize();
    ILFree(pidl);
    return SUCCEEDED(hr);
}

static void DrawPinIcon(HDC hdc, int cx, int cy, int dpi)
{
    const int s = MulDiv(1, dpi, 96);
    HPEN outline = CreatePen(PS_SOLID, 1, RGB(0x5B, 0x67, 0x73));
    HBRUSH head = CreateSolidBrush(RGB(0xB8, 0xC4, 0xD1));
    if (outline && head)
    {
        HGDIOBJ oldP = SelectObject(hdc, outline);
        HGDIOBJ oldB = SelectObject(hdc, head);
        // Horizontal classic Win7 gray pushpin facing left.
        MoveToEx(hdc, cx - 6 * s, cy, nullptr);
        LineTo(hdc, cx - 1 * s, cy);
        Rectangle(hdc, cx - 1 * s, cy - 2 * s, cx + 3 * s, cy + 3 * s);
        Rectangle(hdc, cx + 3 * s, cy - 4 * s, cx + 5 * s, cy + 5 * s);
        SelectObject(hdc, oldB);
        SelectObject(hdc, oldP);
    }
    if (head) DeleteObject(head);
    if (outline) DeleteObject(outline);
}

static void DrawCloseRedIcon(HDC hdc, int cx, int cy, int dpi)
{
    const int half = MulDiv(6, dpi, 96);
    RECT rc{ cx - half, cy - half, cx + half + 1, cy + half + 1 };
    HBRUSH bg = CreateSolidBrush(RGB(0xD9, 0x45, 0x3D));
    HPEN border = CreatePen(PS_SOLID, 1, RGB(0x9E, 0x26, 0x20));
    if (bg && border)
    {
        HGDIOBJ oldB = SelectObject(hdc, bg);
        HGDIOBJ oldP = SelectObject(hdc, border);
        RoundRect(hdc, rc.left, rc.top, rc.right, rc.bottom, 3, 3);
        SelectObject(hdc, oldP);
        SelectObject(hdc, oldB);
    }
    if (bg) DeleteObject(bg);
    if (border) DeleteObject(border);

    HPEN xPen = CreatePen(PS_SOLID, MulDiv(2, dpi, 96), RGB(255, 255, 255));
    if (xPen)
    {
        const int off = MulDiv(3, dpi, 96);
        HGDIOBJ oldP = SelectObject(hdc, xPen);
        MoveToEx(hdc, cx - off, cy - off, nullptr);
        LineTo(hdc, cx + off + 1, cy + off + 1);
        MoveToEx(hdc, cx + off, cy - off, nullptr);
        LineTo(hdc, cx - off - 1, cy + off + 1);
        SelectObject(hdc, oldP);
        DeleteObject(xPen);
    }
}

static void RenderAndPresentJumpList(HWND hWnd)
{
    if (!hWnd || !IsWindow(hWnd))
        return;
    const int dpi = g_jumpState.dpi;
    const int w = g_jumpState.cardW + g_jumpState.padX * 2;
    const int h = g_jumpState.cardH + g_jumpState.padTop + g_jumpState.padBottom;
    if (w < 40 || h < 40)
        return;

    HDC screenDC = GetDC(nullptr);
    if (!screenDC)
        return;
    HDC memDC = CreateCompatibleDC(screenDC);
    if (!memDC)
    {
        ReleaseDC(nullptr, screenDC);
        return;
    }
    BITMAPINFO bmi{};
    bmi.bmiHeader.biSize = sizeof(BITMAPINFOHEADER);
    bmi.bmiHeader.biWidth = w;
    bmi.bmiHeader.biHeight = -h;
    bmi.bmiHeader.biPlanes = 1;
    bmi.bmiHeader.biBitCount = 32;
    bmi.bmiHeader.biCompression = BI_RGB;
    void* bits = nullptr;
    HBITMAP dib = CreateDIBSection(screenDC, &bmi, DIB_RGB_COLORS, &bits, nullptr, 0);
    if (dib && bits)
    {
        auto* px = static_cast<DWORD*>(bits);
        WinMimRenderAeroJumpListBackgroundPixels(
            px, w, h, g_jumpState.padX, g_jumpState.padTop, g_jumpState.padBottom,
            dpi, g_jumpState.hoveredRow, g_jumpState.itemCount);
        HGDIOBJ oldBmp = SelectObject(memDC, dib);

        const bool ru = UseRussianLabels();
        const int frame = MulDiv(6, dpi, 96);
        const int innerX0 = g_jumpState.padX + frame;
        const int innerY0 = g_jumpState.padTop + frame;
        const int innerX1 = w - g_jumpState.padX - frame;
        const int innerY1 = h - g_jumpState.padBottom - frame;

        std::wstring labels[3];
        labels[0] = g_jumpState.appName;
        if (g_jumpState.isPinned)
            labels[1] = ru ? L"\u0418\u0437\u044A\u044F\u0442\u044C \u043F\u0440\u043E\u0433\u0440\u0430\u043C\u043C\u0443 \u0438\u0437 \u043F\u0430\u043D\u0435\u043B\u0438 \u0437\u0430\u0434\u0430\u0447" : L"Unpin this program from taskbar";
        else
            labels[1] = ru ? L"\u0417\u0430\u043A\u0440\u0435\u043F\u0438\u0442\u044C \u043F\u0440\u043E\u0433\u0440\u0430\u043C\u043C\u0443 \u0432 \u043F\u0430\u043D\u0435\u043B\u0438 \u0437\u0430\u0434\u0430\u0447" : L"Pin this program to taskbar";
        if (g_jumpState.windows.size() > 1)
            labels[2] = ru ? L"\u0417\u0430\u043A\u0440\u044B\u0442\u044C \u0432\u0441\u0435 \u043E\u043A\u043D\u0430" : L"Close all windows";
        else
            labels[2] = ru ? L"\u0417\u0430\u043A\u0440\u044B\u0442\u044C \u043E\u043A\u043D\u043E" : L"Close window";

        HFONT font = CreateFontW(-MulDiv(9, dpi, 72), 0, 0, 0, FW_NORMAL, FALSE, FALSE, FALSE,
            DEFAULT_CHARSET, OUT_DEFAULT_PRECIS, CLIP_DEFAULT_PRECIS, ANTIALIASED_QUALITY, DEFAULT_PITCH | FF_SWISS, L"Segoe UI");
        HGDIOBJ oldFont = font ? SelectObject(memDC, font) : nullptr;
        SetBkMode(memDC, TRANSPARENT);
        SetTextColor(memDC, RGB(0, 0, 0));

        const int iconSize = MulDiv(16, dpi, 96);
        for (int i = 0; i < g_jumpState.itemCount; ++i)
        {
            RECT rcRow{};
            int iconCx = 0, textLx = 0;
            WinMimComputeJumpListRowRect(g_jumpState.padX, g_jumpState.padTop, g_jumpState.cardW, i, dpi, rcRow, iconCx, textLx);
            const int cy = (rcRow.top + rcRow.bottom) / 2;
            if (i == 0 && g_jumpState.appIcon)
            {
                DrawIconEx_orig
                    ? DrawIconEx_orig(memDC, iconCx - iconSize / 2, cy - iconSize / 2, g_jumpState.appIcon, iconSize, iconSize, 0, nullptr, DI_NORMAL)
                    : DrawIconEx(memDC, iconCx - iconSize / 2, cy - iconSize / 2, g_jumpState.appIcon, iconSize, iconSize, 0, nullptr, DI_NORMAL);
            }
            else if (i == 1)
            {
                DrawPinIcon(memDC, iconCx, cy, dpi);
            }
            else if (i == 2)
            {
                DrawCloseRedIcon(memDC, iconCx, cy, dpi);
            }
            RECT rcText{ textLx, rcRow.top, rcRow.right - MulDiv(4, dpi, 96), rcRow.bottom };
            DrawTextW(memDC, labels[i].c_str(), -1, &rcText, DT_SINGLELINE | DT_LEFT | DT_VCENTER | DT_NOPREFIX | DT_END_ELLIPSIS);
        }
        if (oldFont) SelectObject(memDC, oldFont);
        if (font) DeleteObject(font);

        // Force opaque alpha inside the light panel so GDI text/icons never turn transparent under ULW_ALPHA.
        for (int y = innerY0; y < innerY1; ++y)
        {
            DWORD* row = px + static_cast<size_t>(y) * w;
            for (int x = innerX0; x < innerX1; ++x)
                row[x] |= 0xFF000000u;
        }

        RECT rcWin{};
        GetWindowRect(hWnd, &rcWin);
        POINT ptDst{ rcWin.left, rcWin.top };
        SIZE szWnd{ w, h };
        POINT ptSrc{ 0, 0 };
        BLENDFUNCTION bf{ AC_SRC_OVER, 0, 255, AC_SRC_ALPHA };
        UpdateLayeredWindow(hWnd, screenDC, &ptDst, &szWnd, memDC, &ptSrc, 0, &bf, ULW_ALPHA);
        SelectObject(memDC, oldBmp);
    }
    if (dib) DeleteObject(dib);
    DeleteDC(memDC);
    ReleaseDC(nullptr, screenDC);
}

static void CloseJumpListWindow()
{
    if (g_jumpListWnd && IsWindow(g_jumpListWnd))
        ShowWindow(g_jumpListWnd, SW_HIDE);
    if (g_jumpState.appIcon)
    {
        DestroyIcon(g_jumpState.appIcon);
        g_jumpState.appIcon = nullptr;
    }
    g_jumpState.windows.clear();
    g_jumpState.hoveredRow = -1;
}

static void ExecuteJumpListRow(int row)
{
    if (row < 0 || row >= g_jumpState.itemCount)
        return;
    std::wstring exe = g_jumpState.exePath;
    std::wstring lnk = g_jumpState.shortcutPath;
    bool wasPinned = g_jumpState.isPinned;
    std::vector<HWND> wins = g_jumpState.windows;
    CloseJumpListWindow();

    if (row == 0 && !exe.empty())
    {
        ShellExecuteW(nullptr, L"open", exe.c_str(), nullptr, nullptr, SW_SHOWNORMAL);
    }
    else if (row == 1)
    {
        const std::wstring& target = (!lnk.empty() && wasPinned) ? lnk : (!exe.empty() ? exe : lnk);
        ModifyPinnedStateViaCom(target, !wasPinned);
    }
    else if (row == 2)
    {
        for (HWND hw : wins)
        {
            if (IsWindow(hw))
                PostMessageW(hw, WM_SYSCOMMAND, SC_CLOSE, 0);
        }
    }
}

static int HitTestJumpListRow(int x, int y)
{
    for (int i = 0; i < g_jumpState.itemCount; ++i)
    {
        RECT rcRow{};
        int iconCx = 0, textLx = 0;
        WinMimComputeJumpListRowRect(g_jumpState.padX, g_jumpState.padTop, g_jumpState.cardW, i, g_jumpState.dpi, rcRow, iconCx, textLx);
        if (x >= rcRow.left && x < rcRow.right && y >= rcRow.top && y < rcRow.bottom)
            return i;
    }
    return -1;
}

static LRESULT CALLBACK WinMimJumpListProc(HWND hWnd, UINT uMsg, WPARAM wParam, LPARAM lParam)
{
    switch (uMsg)
    {
        case kWinMimDestroyJumpListMsg:
            DestroyWindow(hWnd);
            return 1;
        case WM_ERASEBKGND:
            return 1;
        case WM_MOUSEMOVE:
        {
            int hit = HitTestJumpListRow(static_cast<short>(LOWORD(lParam)), static_cast<short>(HIWORD(lParam)));
            if (hit != g_jumpState.hoveredRow)
            {
                g_jumpState.hoveredRow = hit;
                TRACKMOUSEEVENT tme{ sizeof(tme), TME_LEAVE, hWnd, 0 };
                TrackMouseEvent(&tme);
                RenderAndPresentJumpList(hWnd);
            }
            return 0;
        }
        case WM_MOUSELEAVE:
            if (g_jumpState.hoveredRow != -1)
            {
                g_jumpState.hoveredRow = -1;
                RenderAndPresentJumpList(hWnd);
            }
            return 0;
        case WM_LBUTTONUP:
        {
            int hit = HitTestJumpListRow(static_cast<short>(LOWORD(lParam)), static_cast<short>(HIWORD(lParam)));
            if (hit >= 0)
                ExecuteJumpListRow(hit);
            else
                CloseJumpListWindow();
            return 0;
        }
        case WM_KEYDOWN:
            if (wParam == VK_ESCAPE)
            {
                CloseJumpListWindow();
                return 0;
            }
            if (wParam == VK_DOWN)
            {
                g_jumpState.hoveredRow = (g_jumpState.hoveredRow + 1) % g_jumpState.itemCount;
                RenderAndPresentJumpList(hWnd);
                return 0;
            }
            if (wParam == VK_UP)
            {
                g_jumpState.hoveredRow = (g_jumpState.hoveredRow <= 0) ? (g_jumpState.itemCount - 1) : (g_jumpState.hoveredRow - 1);
                RenderAndPresentJumpList(hWnd);
                return 0;
            }
            if ((wParam == VK_RETURN || wParam == VK_SPACE) && g_jumpState.hoveredRow >= 0)
            {
                ExecuteJumpListRow(g_jumpState.hoveredRow);
                return 0;
            }
            break;
        case WM_ACTIVATE:
            if (LOWORD(wParam) == WA_INACTIVE)
                CloseJumpListWindow();
            return 0;
    }
    return DefWindowProcW(hWnd, uMsg, wParam, lParam);
}

static bool TryShowWin7JumpListForTaskButton(HWND hTaskList, const POINT& ptClient)
{
    if (!g_jumpListClassRegistered || !hTaskList || !IsWindow(hTaskList))
        return false;
    TaskButtonHit hit{};
    bool found = false;
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        auto it = g_taskButtonHits.find(hTaskList);
        if (it != g_taskButtonHits.end())
        {
            for (const auto& b : it->second)
            {
                if (PtInRect(&b.rcBtn, ptClient))
                {
                    hit = b;
                    found = true;
                    break;
                }
            }
        }
    }
    if (!found || !hit.group)
        return false;

    std::vector<HWND> windows;
    std::wstring exePath;
    std::wstring shortcutPath;

    if (CTaskBtnGroup_GetTaskItem_orig && CWindowTaskItem_GetWindow_orig)
    {
        int n = hit.numItems > 0 ? hit.numItems : (CTaskBtnGroup_GetNumItems_orig ? CTaskBtnGroup_GetNumItems_orig(hit.group) : 0);
        for (int i = 0; i < n && i < 32; ++i)
        {
            void* item = CTaskBtnGroup_GetTaskItem_orig(hit.group, i);
            if (!item)
                continue;
            HWND hw = CWindowTaskItem_GetWindow_orig(item);
            if (!hw || !IsWindow(hw))
                continue;
            windows.push_back(hw);
            if (exePath.empty())
            {
                DWORD pid = 0;
                GetWindowThreadProcessId(hw, &pid);
                if (pid)
                {
                    HANDLE hProc = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, FALSE, pid);
                    if (hProc)
                    {
                        wchar_t buf[MAX_PATH]{};
                        DWORD len = MAX_PATH;
                        if (QueryFullProcessImageNameW(hProc, 0, buf, &len) && len > 0)
                            exePath.assign(buf, len);
                        CloseHandle(hProc);
                    }
                }
            }
        }
    }
    if (CTaskBtnGroup_GetGroup_orig && CTaskGroup_GetShortcutPath_orig)
    {
        if (void* grp = CTaskBtnGroup_GetGroup_orig(hit.group))
        {
            if (LPCWSTR lnk = CTaskGroup_GetShortcutPath_orig(grp))
                shortcutPath = lnk;
        }
    }
    if (exePath.empty() && !shortcutPath.empty())
        exePath = shortcutPath;
    if (exePath.empty())
        return false;

    // Defer UWP ApplicationFrameHost items to native light Windows 10 Jump List.
    if (ContainsInsensitive(exePath.c_str(), L"\\ApplicationFrameHost.exe"))
        return false;

    SHFILEINFOW sfi{};
    std::wstring appName;
    HICON appIcon = nullptr;
    if (SHGetFileInfoW(exePath.c_str(), 0, &sfi, sizeof(sfi), SHGFI_DISPLAYNAME | SHGFI_ICON | SHGFI_SMALLICON))
    {
        appName = sfi.szDisplayName;
        appIcon = sfi.hIcon;
    }
    if (appName.empty())
    {
        const wchar_t* base = wcsrchr(exePath.c_str(), L'\\');
        appName = base ? (base + 1) : exePath;
    }
    if (!appIcon)
    {
        HICON smallIc = nullptr;
        if (ExtractIconExW(exePath.c_str(), 0, nullptr, &smallIc, 1) > 0 && smallIc)
            appIcon = smallIc;
    }

    const int itemCount = windows.empty() ? 2 : 3;
    bool isPinned = hit.isPinned;
    if (!isPinned)
        isPinned = QueryPinnedStateViaCom(!shortcutPath.empty() ? shortcutPath : exePath);

    RECT rcBtnScreen = hit.rcBtn;
    MapWindowPoints(hTaskList, nullptr, reinterpret_cast<LPPOINT>(&rcBtnScreen), 2);
    HMONITOR hm = MonitorFromRect(&rcBtnScreen, MONITOR_DEFAULTTONEAREST);
    MONITORINFO mi{ sizeof(mi) };
    if (!hm || !GetMonitorInfoW(hm, &mi))
    {
        if (appIcon) DestroyIcon(appIcon);
        return false;
    }

    CloseJumpListWindow();
    const int dpi = static_cast<int>(GetWindowDpiSafe(hTaskList));
    RECT rcCard{}, rcWin{};
    int padX = 0, padTop = 0, padBottom = 0;
    WinMimComputeJumpListLayout(rcBtnScreen, mi.rcWork, itemCount, dpi, rcCard, rcWin, padX, padTop, padBottom);

    g_jumpState.exePath = exePath;
    g_jumpState.shortcutPath = shortcutPath;
    g_jumpState.appName = appName;
    g_jumpState.windows = std::move(windows);
    g_jumpState.appIcon = appIcon;
    g_jumpState.isPinned = isPinned;
    g_jumpState.dpi = dpi;
    g_jumpState.padX = padX;
    g_jumpState.padTop = padTop;
    g_jumpState.padBottom = padBottom;
    g_jumpState.cardW = rcCard.right - rcCard.left;
    g_jumpState.cardH = rcCard.bottom - rcCard.top;
    g_jumpState.hoveredRow = -1;
    g_jumpState.itemCount = itemCount;

    if (!g_jumpListWnd || !IsWindow(g_jumpListWnd))
    {
        g_jumpListWnd = CreateWindowExW_orig(
            WS_EX_LAYERED | WS_EX_TOOLWINDOW | WS_EX_TOPMOST,
            kJumpListClassName, L"", WS_POPUP,
            rcWin.left, rcWin.top, rcWin.right - rcWin.left, rcWin.bottom - rcWin.top,
            nullptr, nullptr, GetModuleHandleW(nullptr), nullptr);
        if (!g_jumpListWnd)
        {
            CloseJumpListWindow();
            return false;
        }
    }
    SetWindowPos(g_jumpListWnd, HWND_TOPMOST, rcWin.left, rcWin.top,
        rcWin.right - rcWin.left, rcWin.bottom - rcWin.top, SWP_SHOWWINDOW);
    SetForegroundWindow(g_jumpListWnd);
    RenderAndPresentJumpList(g_jumpListWnd);
    return true;
}

static LSTATUS WINAPI RegGetValueW_explorerHook(
    HKEY hkey, LPCWSTR lpSubKey, LPCWSTR lpValue, DWORD dwFlags, LPDWORD pdwType, PVOID pvData, LPDWORD pcbData)
{
    if (!g_unloading.load(std::memory_order_acquire) && lpValue && _wcsicmp(lpValue, L"SystemUsesLightTheme") == 0)
    {
        if (pdwType)
            *pdwType = REG_DWORD;
        if (pcbData)
        {
            if (pvData && *pcbData < sizeof(DWORD))
            {
                *pcbData = sizeof(DWORD);
                return ERROR_MORE_DATA;
            }
            *pcbData = sizeof(DWORD);
        }
        if (pvData)
            *static_cast<DWORD*>(pvData) = 0;
        return ERROR_SUCCESS;
    }
    return RegGetValueW_orig(hkey, lpSubKey, lpValue, dwFlags, pdwType, pvData, pcbData);
}

static LSTATUS WINAPI RegQueryValueExW_explorerHook(
    HKEY hKey, LPCWSTR lpValueName, LPDWORD lpReserved, LPDWORD lpType, LPBYTE lpData, LPDWORD lpcbData)
{
    if (!g_unloading.load(std::memory_order_acquire) && lpValueName && _wcsicmp(lpValueName, L"SystemUsesLightTheme") == 0)
    {
        if (lpType)
            *lpType = REG_DWORD;
        if (lpcbData)
        {
            if (lpData && *lpcbData < sizeof(DWORD))
            {
                *lpcbData = sizeof(DWORD);
                return ERROR_MORE_DATA;
            }
            *lpcbData = sizeof(DWORD);
        }
        if (lpData)
            *reinterpret_cast<DWORD*>(lpData) = 0;
        return ERROR_SUCCESS;
    }
    return RegQueryValueExW_orig(hKey, lpValueName, lpReserved, lpType, lpData, lpcbData);
}

static BOOL WINAPI ShouldSystemUseDarkMode_hook()
{
    if (!g_unloading.load(std::memory_order_acquire))
        return TRUE;
    return ShouldSystemUseDarkMode_orig ? ShouldSystemUseDarkMode_orig() : FALSE;
}

BOOL Wh_ModInit(void)
{
    auto lang = Wh_GetStringSetting(L"uiLanguage");
    g_uiLanguage = lang ? lang : L"";
    Wh_FreeStringSetting(lang);
    for (auto& c : g_uiLanguage)
        c = std::towlower(c);

    // Keep explorer.exe taskbar/tray on dark mode (white clock/icons) while global SystemUsesLightTheme=1 renders light Jump Lists.
    HMODULE hRegMod = GetModuleHandleW(L"kernelbase.dll");
    if (!hRegMod)
        hRegMod = GetModuleHandleW(L"advapi32.dll");
    if (hRegMod)
    {
        if (auto pRegGet = GetProcAddress(hRegMod, "RegGetValueW"))
        {
            WindhawkUtils::SetFunctionHook(
                reinterpret_cast<void*>(pRegGet),
                reinterpret_cast<void*>(RegGetValueW_explorerHook),
                reinterpret_cast<void**>(&RegGetValueW_orig));
        }
        if (auto pRegQuery = GetProcAddress(hRegMod, "RegQueryValueExW"))
        {
            WindhawkUtils::SetFunctionHook(
                reinterpret_cast<void*>(pRegQuery),
                reinterpret_cast<void*>(RegQueryValueExW_explorerHook),
                reinterpret_cast<void**>(&RegQueryValueExW_orig));
        }
    }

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
        },
        {
            {
                L"public: virtual struct ITaskItem * __cdecl CTaskBtnGroup::GetTaskItem(int)",
                L"public: virtual struct ITaskItem * __ptr64 __cdecl CTaskBtnGroup::GetTaskItem(int) __ptr64"
            },
            reinterpret_cast<void**>(&CTaskBtnGroup_GetTaskItem_orig),
            nullptr,
            true
        },
        {
            {
                L"public: virtual struct ITaskGroup * __cdecl CTaskBtnGroup::GetGroup(void)",
                L"public: virtual struct ITaskGroup * __ptr64 __cdecl CTaskBtnGroup::GetGroup(void) __ptr64"
            },
            reinterpret_cast<void**>(&CTaskBtnGroup_GetGroup_orig),
            nullptr,
            true
        },
        {
            {
                L"public: virtual struct HWND__ * __cdecl CWindowTaskItem::GetWindow(void)",
                L"public: virtual struct HWND__ * __ptr64 __cdecl CWindowTaskItem::GetWindow(void) __ptr64"
            },
            reinterpret_cast<void**>(&CWindowTaskItem_GetWindow_orig),
            nullptr,
            true
        },
        {
            {
                L"public: virtual unsigned short const * __cdecl CTaskGroup::GetShortcutPath(void)",
                L"public: virtual wchar_t const * __cdecl CTaskGroup::GetShortcutPath(void)"
            },
            reinterpret_cast<void**>(&CTaskGroup_GetShortcutPath_orig),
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
        if (auto pGetMargins = GetProcAddress(hUxTheme, "GetThemeMargins"))
        {
            WindhawkUtils::SetFunctionHook(
                reinterpret_cast<void*>(pGetMargins),
                reinterpret_cast<void*>(GetThemeMargins_hook),
                reinterpret_cast<void**>(&GetThemeMargins_orig));
        }
        if (auto pGetPartSize = GetProcAddress(hUxTheme, "GetThemePartSize"))
        {
            WindhawkUtils::SetFunctionHook(
                reinterpret_cast<void*>(pGetPartSize),
                reinterpret_cast<void*>(GetThemePartSize_hook),
                reinterpret_cast<void**>(&GetThemePartSize_orig));
        }
        AllowDarkModeForWindow_fn = reinterpret_cast<AllowDarkModeForWindow_t>(
            GetProcAddress(hUxTheme, MAKEINTRESOURCEA(133)));
        if (auto pShouldSysDark = GetProcAddress(hUxTheme, MAKEINTRESOURCEA(138)))
        {
            WindhawkUtils::SetFunctionHook(
                reinterpret_cast<void*>(pShouldSysDark),
                reinterpret_cast<void*>(ShouldSystemUseDarkMode_hook),
                reinterpret_cast<void**>(&ShouldSystemUseDarkMode_orig));
        }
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
        if (auto pDrawIconEx = GetProcAddress(hUser32, "DrawIconEx"))
        {
            WindhawkUtils::SetFunctionHook(
                reinterpret_cast<void*>(pDrawIconEx),
                reinterpret_cast<void*>(DrawIconEx_hook),
                reinterpret_cast<void**>(&DrawIconEx_orig));
        }
        if (auto pEndPaint = GetProcAddress(hUser32, "EndPaint"))
        {
            WindhawkUtils::SetFunctionHook(
                reinterpret_cast<void*>(pEndPaint),
                reinterpret_cast<void*>(EndPaint_hook),
                reinterpret_cast<void**>(&EndPaint_orig));
        }
        if (auto pCreateInBand = GetProcAddress(hUser32, "CreateWindowInBand"))
        {
            WindhawkUtils::SetFunctionHook(
                reinterpret_cast<void*>(pCreateInBand),
                reinterpret_cast<void*>(CreateWindowInBand_hook),
                reinterpret_cast<void**>(&CreateWindowInBand_orig));
        }
        if (auto pCreateInBandEx = GetProcAddress(hUser32, "CreateWindowInBandEx"))
        {
            WindhawkUtils::SetFunctionHook(
                reinterpret_cast<void*>(pCreateInBandEx),
                reinterpret_cast<void*>(CreateWindowInBandEx_hook),
                reinterpret_cast<void**>(&CreateWindowInBandEx_orig));
        }
    }
    if (HMODULE hGdi32 = GetModuleHandleW(L"gdi32.dll"))
    {
        if (auto pGdiAlpha = GetProcAddress(hGdi32, "GdiAlphaBlend"))
        {
            WindhawkUtils::SetFunctionHook(
                reinterpret_cast<void*>(pGdiAlpha),
                reinterpret_cast<void*>(GdiAlphaBlend_hook),
                reinterpret_cast<void**>(&GdiAlphaBlend_orig));
        }
    }
    if (HMODULE hComCtl = GetModuleHandleW(L"comctl32.dll"))
    {
        if (auto pImlDraw = GetProcAddress(hComCtl, "ImageList_DrawIndirect"))
        {
            WindhawkUtils::SetFunctionHook(
                reinterpret_cast<void*>(pImlDraw),
                reinterpret_cast<void*>(ImageList_DrawIndirect_hook),
                reinterpret_cast<void**>(&ImageList_DrawIndirect_orig));
        }
    }
    if (HMODULE hMsImg = LoadLibraryW(L"msimg32.dll"))
        g_alphaBlendFn = reinterpret_cast<AlphaBlendFn_t>(GetProcAddress(hMsImg, "AlphaBlend"));

    WNDCLASSW wc{};
    wc.lpfnWndProc = WinMimLangBarProc;
    wc.hInstance = GetModuleHandleW(nullptr);
    wc.hCursor = LoadCursorW(nullptr, IDC_ARROW);
    wc.lpszClassName = kLangBarClassName;
    if (RegisterClassW(&wc) || GetLastError() == ERROR_CLASS_ALREADY_EXISTS)
        g_langBarClassRegistered = true;

    WNDCLASSW wcRim{};
    wcRim.lpfnWndProc = WinMimPreviewRimProc;
    wcRim.hInstance = GetModuleHandleW(nullptr);
    wcRim.lpszClassName = kPreviewRimClassName;
    if (RegisterClassW(&wcRim) || GetLastError() == ERROR_CLASS_ALREADY_EXISTS)
        g_previewRimClassRegistered = true;

    WNDCLASSW wcJump{};
    wcJump.lpfnWndProc = WinMimJumpListProc;
    wcJump.hInstance = GetModuleHandleW(nullptr);
    wcJump.hCursor = LoadCursorW(nullptr, IDC_ARROW);
    wcJump.lpszClassName = kJumpListClassName;
    if (RegisterClassW(&wcJump) || GetLastError() == ERROR_CLASS_ALREADY_EXISTS)
        g_jumpListClassRegistered = true;

    WNDCLASSW wcOvRim{};
    wcOvRim.lpfnWndProc = WinMimOverflowRimProc;
    wcOvRim.hInstance = GetModuleHandleW(nullptr);
    wcOvRim.lpszClassName = kOverflowRimClassName;
    if (RegisterClassW(&wcOvRim) || GetLastError() == ERROR_CLASS_ALREADY_EXISTS)
        g_overflowRimClassRegistered = true;

    g_stopDeferredEvent = CreateEventW(nullptr, TRUE, FALSE, nullptr);
    SubclassAllTrayHierarchies();
    SubclassExistingPopups();

    return TRUE;
}

static void RefreshSingleTrayLayout(HWND hTray, bool allowSubclass)
{
    if (!hTray || !IsWindow(hTray))
        return;
    if (allowSubclass && !g_unloading.load(std::memory_order_acquire))
        SubclassTrayHierarchy(hTray);
    RECT rc{};
    if (GetClientRect(hTray, &rc))
    {
        const int w = rc.right - rc.left;
        const int h = rc.bottom - rc.top;
        if (w > 16 && h > 16)
        {
            // Toggle client size by 1px and back so Explorer runs a full TrayNotify/ShowDesktop layout pass on first Apply.
            if (w > h)
                SendNotifyMessageW(hTray, WM_SIZE, SIZE_RESTORED, MAKELPARAM(w - 1, h));
            else
                SendNotifyMessageW(hTray, WM_SIZE, SIZE_RESTORED, MAKELPARAM(w, h - 1));
            SendNotifyMessageW(hTray, WM_SIZE, SIZE_RESTORED, MAKELPARAM(w, h));
        }
    }
    if (HWND hNotify = FindWindowExW(hTray, nullptr, L"TrayNotifyWnd", nullptr))
    {
        HWND hClock = FindWindowExW(hNotify, nullptr, L"TrayClockWClass", nullptr);
        HWND hShow = FindWindowExW(hNotify, nullptr, L"TrayShowDesktopButtonWClass", nullptr);
        if (hClock)
            SetWindowPos(hClock, nullptr, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        if (hShow)
            SetWindowPos(hShow, nullptr, 0, 0, 0, 0, SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
        if (allowSubclass)
        {
            RECT rT{}, rN{}, rC{}, rS{};
            GetWindowRect(hTray, &rT);
            GetWindowRect(hNotify, &rN);
            if (hClock) GetWindowRect(hClock, &rC);
            if (hShow) GetWindowRect(hShow, &rS);
            Wh_Log(L"TrayLayout tray=(%ld,%ld,%ld,%ld) notify=(%ld,%ld,%ld,%ld) clock=(%ld,%ld,%ld,%ld) show=(%ld,%ld,%ld,%ld)",
                rT.left, rT.top, rT.right, rT.bottom,
                rN.left, rN.top, rN.right, rN.bottom,
                rC.left, rC.top, rC.right, rC.bottom,
                rS.left, rS.top, rS.right, rS.bottom);
        }
    }
    if (allowSubclass && !g_unloading.load(std::memory_order_acquire))
    {
        EnsureOverlayWinEventHook(hTray);
        EnsureLangBarWindowForTray(hTray);
    }
    RedrawWindow(hTray, nullptr, nullptr, RDW_INVALIDATE | RDW_ALLCHILDREN | RDW_UPDATENOW);
}

static void ForEachCurrentProcessTray(void (*callback)(HWND, bool), bool allowSubclass)
{
    DWORD curPid = GetCurrentProcessId();
    HWND hMain = FindWindowW(L"Shell_TrayWnd", nullptr);
    if (hMain)
    {
        DWORD pid = 0;
        GetWindowThreadProcessId(hMain, &pid);
        if (pid == curPid)
            callback(hMain, allowSubclass);
    }
    HWND hSec = nullptr;
    while ((hSec = FindWindowExW(nullptr, hSec, L"Shell_SecondaryTrayWnd", nullptr)))
    {
        DWORD pid = 0;
        GetWindowThreadProcessId(hSec, &pid);
        if (pid == curPid)
            callback(hSec, allowSubclass);
    }
}

static void RefreshTaskbarLayout()
{
    if (g_unloading.load(std::memory_order_acquire))
        return;
    ForEachCurrentProcessTray(RefreshSingleTrayLayout, true);
    InvalidateAllTaskLists();
}

static void InvalidateTaskbarOnUnload()
{
    // Redraw-only teardown: never re-register subclasses while unloading the DLL.
    ForEachCurrentProcessTray(RefreshSingleTrayLayout, false);
    InvalidateAllTaskLists();
}

static bool NeedsShowDesktopResize(HWND hTray)
{
    if (!hTray || !IsWindow(hTray))
        return false;
    HWND hNotify = FindWindowExW(hTray, nullptr, L"TrayNotifyWnd", nullptr);
    HWND hShow = hNotify ? FindWindowExW(hNotify, nullptr, L"TrayShowDesktopButtonWClass", nullptr) : nullptr;
    if (!hShow)
        return true;
    RECT rc{}, rcTray{};
    if (!GetWindowRect(hShow, &rc) || !GetWindowRect(hTray, &rcTray))
        return false;
    const int dpi = static_cast<int>(GetWindowDpiSafe(hTray));
    const int expected = MulDiv(15, dpi, 96);
    if (IsTrayWindowHorizontal(hTray))
        return (rc.right - rc.left) < expected || rc.right != rcTray.right;
    return (rc.bottom - rc.top) < expected || rc.bottom != rcTray.bottom;
}

static DWORD WINAPI DeferredLayoutThreadProc(LPVOID)
{
    // Non-blocking worker: only waits on g_stopDeferredEvent and posts a refresh message
    // to Explorer's UI thread so WaitForSingleObject(..., INFINITE) can never deadlock.
    constexpr DWORD kDelays[] = { 400, 1400, 3200 };
    const DWORD curPid = GetCurrentProcessId();
    for (DWORD delay : kDelays)
    {
        if (g_stopDeferredEvent && WaitForSingleObject(g_stopDeferredEvent, delay) == WAIT_OBJECT_0)
            return 0;
        if (g_unloading.load(std::memory_order_acquire))
            return 0;
        HWND hMain = FindWindowW(L"Shell_TrayWnd", nullptr);
        if (hMain)
        {
            DWORD pid = 0;
            GetWindowThreadProcessId(hMain, &pid);
            if (pid == curPid)
            {
                HWND hNotify = FindWindowExW(hMain, nullptr, L"TrayNotifyWnd", nullptr);
                if (hNotify && (NeedsShowDesktopResize(hMain) || NeedsLangBarSync(hMain) || NeedsTrayNonOverlapFix(hMain)))
                    PostMessageW(hNotify, kWinMimDeferredRefreshMsg, 0, 0);
            }
        }
    }
    return 0;
}

void Wh_ModAfterInit(void)
{
    RefreshTaskbarLayout();
    if (!g_unloading.load(std::memory_order_acquire) && g_stopDeferredEvent && !g_deferredThread)
        g_deferredThread = CreateThread(nullptr, 0, DeferredLayoutThreadProc, nullptr, 0, nullptr);
}

void Wh_ModUninit(void)
{
    g_unloading.store(true, std::memory_order_release);
    if (g_stopDeferredEvent)
        SetEvent(g_stopDeferredEvent);
    if (g_deferredThread)
    {
        WaitForSingleObject(g_deferredThread, INFINITE);
        CloseHandle(g_deferredThread);
        g_deferredThread = nullptr;
    }
    if (g_stopDeferredEvent)
    {
        CloseHandle(g_stopDeferredEvent);
        g_stopDeferredEvent = nullptr;
    }
    std::unordered_set<HWND> taskLists;
    std::unordered_map<HWND, HTHEME> themes;
    std::unordered_set<HWND> popups;
    std::unordered_set<HWND> chevrons;
    std::unordered_set<HWND> thumbnails;
    std::unordered_set<HWND> layoutWindows;
    std::unordered_set<HWND> showDesktops;
    std::unordered_map<HWND, OverlayRegionState> overlayRegions;
    std::unordered_map<HWND, HWND> langBars;
    std::unordered_map<HWND, ShowDesktopThemeEntry> showThemes;
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        taskLists.swap(g_subclassedTaskLists);
        themes.swap(g_taskListThemes);
        popups.swap(g_subclassedPopups);
        chevrons.swap(g_subclassedChevrons);
        thumbnails.swap(g_subclassedThumbnails);
        overlayRegions.swap(g_overlayRegions);
        langBars.swap(g_langBarWindows);
        layoutWindows.swap(g_subclassedLayoutWindows);
        showDesktops.swap(g_subclassedShowDesktop);
        showThemes.swap(g_showDesktopThemes);
        g_hotShowDesktop.clear();
        g_pressedShowDesktop.clear();
        g_extendedUiThemes.clear();
        g_taskBandThemes.clear();
        g_overflowFlyoutThemes.clear();
    }
    bool allLangDestroyed = true;
    for (const auto& [_, hLang] : langBars)
    {
        if (!IsWindow(hLang))
            continue;
        if (GetWindowThreadProcessId(hLang, nullptr) == GetCurrentThreadId())
        {
            KillTimer(hLang, kLangBarTimerId);
            DestroyWindow(hLang);
        }
        else
        {
            DWORD_PTR res = 0;
            SendMessageTimeoutW(hLang, kWinMimDestroyLangBarMsg, 0, 0, SMTO_ABORTIFHUNG | SMTO_NORMAL, 2000, &res);
        }
        if (IsWindow(hLang))
            allLangDestroyed = false;
    }
    if (g_langBarClassRegistered && allLangDestroyed)
    {
        UnregisterClassW(kLangBarClassName, GetModuleHandleW(nullptr));
        g_langBarClassRegistered = false;
    }
    HWND hRim = nullptr;
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        hRim = g_previewRimWnd;
        g_previewRimWnd = nullptr;
        g_previewRimOwnerOverlay = nullptr;
    }
    bool rimDestroyed = true;
    if (hRim && IsWindow(hRim))
    {
        if (GetWindowThreadProcessId(hRim, nullptr) == GetCurrentThreadId())
        {
            KillTimer(hRim, kPreviewRimTimerId);
            DestroyWindow(hRim);
        }
        else
        {
            DWORD_PTR res = 0;
            SendMessageTimeoutW(hRim, kWinMimDestroyPreviewRimMsg, 0, 0, SMTO_ABORTIFHUNG | SMTO_NORMAL, 2000, &res);
        }
        if (IsWindow(hRim))
            rimDestroyed = false;
    }
    if (g_previewRimClassRegistered && rimDestroyed)
    {
        UnregisterClassW(kPreviewRimClassName, GetModuleHandleW(nullptr));
        g_previewRimClassRegistered = false;
    }
    HWND hJump = g_jumpListWnd;
    g_jumpListWnd = nullptr;
    if (g_jumpState.appIcon)
    {
        DestroyIcon(g_jumpState.appIcon);
        g_jumpState.appIcon = nullptr;
    }
    g_jumpState.windows.clear();
    bool jumpDestroyed = true;
    if (hJump && IsWindow(hJump))
    {
        if (GetWindowThreadProcessId(hJump, nullptr) == GetCurrentThreadId())
            DestroyWindow(hJump);
        else
        {
            DWORD_PTR res = 0;
            SendMessageTimeoutW(hJump, kWinMimDestroyJumpListMsg, 0, 0, SMTO_ABORTIFHUNG | SMTO_NORMAL, 2000, &res);
        }
        if (IsWindow(hJump))
            jumpDestroyed = false;
    }
    if (g_jumpListClassRegistered && jumpDestroyed)
    {
        UnregisterClassW(kJumpListClassName, GetModuleHandleW(nullptr));
        g_jumpListClassRegistered = false;
    }
    HWND hOvRim = nullptr;
    {
        std::lock_guard<std::mutex> lock(g_stateMutex);
        hOvRim = g_overflowRimWnd;
        g_overflowRimWnd = nullptr;
        g_overflowRimOwner = nullptr;
        g_taskButtonHits.clear();
    }
    bool ovRimDestroyed = true;
    if (hOvRim && IsWindow(hOvRim))
    {
        if (GetWindowThreadProcessId(hOvRim, nullptr) == GetCurrentThreadId())
        {
            KillTimer(hOvRim, kOverflowRimTimerId);
            DestroyWindow(hOvRim);
        }
        else
        {
            DWORD_PTR res = 0;
            SendMessageTimeoutW(hOvRim, kWinMimDestroyOverflowRimMsg, 0, 0, SMTO_ABORTIFHUNG | SMTO_NORMAL, 2000, &res);
        }
        if (IsWindow(hOvRim))
            ovRimDestroyed = false;
    }
    if (g_overflowRimClassRegistered && ovRimDestroyed)
    {
        UnregisterClassW(kOverflowRimClassName, GetModuleHandleW(nullptr));
        g_overflowRimClassRegistered = false;
    }
    if (g_overlayEventHook)
    {
        if (g_overlayEventHookTid == GetCurrentThreadId())
        {
            UnhookWinEvent(g_overlayEventHook);
            g_overlayEventHook = nullptr;
            g_overlayEventHookTid = 0;
        }
        else
        {
            HWND hMain = FindWindowW(L"Shell_TrayWnd", nullptr);
            HWND hNotify = hMain ? FindWindowExW(hMain, nullptr, L"TrayNotifyWnd", nullptr) : nullptr;
            if (hNotify)
            {
                DWORD_PTR res = 0;
                SendMessageTimeoutW(hNotify, kWinMimCleanupOverlayHookMsg, 0, 0, SMTO_ABORTIFHUNG | SMTO_NORMAL, 2000, &res);
            }
        }
    }
    for (HWND hList : taskLists)
        WindhawkUtils::RemoveWindowSubclassFromAnyThread(hList, TaskListSubclassProc);
    for (HWND hLayout : layoutWindows)
        WindhawkUtils::RemoveWindowSubclassFromAnyThread(hLayout, LayoutSubclassProc);
    for (HWND hShow : showDesktops)
        WindhawkUtils::RemoveWindowSubclassFromAnyThread(hShow, ShowDesktopSubclassProc);
    for (HWND hPopup : popups)
        WindhawkUtils::RemoveWindowSubclassFromAnyThread(hPopup, AeroPopupSubclassProc);
    for (HWND hChevron : chevrons)
        WindhawkUtils::RemoveWindowSubclassFromAnyThread(hChevron, ChevronSubclassProc);
    for (HWND hThumb : thumbnails)
        WindhawkUtils::RemoveWindowSubclassFromAnyThread(hThumb, TaskListThumbnailSubclassProc);
    for (const auto& [hOverlay, st] : overlayRegions)
    {
        if (st.regionApplied && IsWindow(hOverlay))
        {
            HRGN restore = st.hadOrigRegion ? st.origRegion : nullptr;
            if (!SetWindowRgn(hOverlay, restore, TRUE) && st.origRegion)
                DeleteObject(st.origRegion);
        }
        else if (st.origRegion)
        {
            DeleteObject(st.origRegion);
        }
    }
    for (const auto& [_, hTheme] : themes)
    {
        if (hTheme)
            CloseThemeData(hTheme);
    }
    for (const auto& [_, entry] : showThemes)
    {
        if (entry.theme)
            CloseThemeData(entry.theme);
    }
    InvalidateTaskbarOnUnload();
}
#endif // WINMIM_GEOMETRY_TEST_ONLY
