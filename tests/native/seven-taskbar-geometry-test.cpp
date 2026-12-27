#define WINMIM_GEOMETRY_TEST_ONLY
#include "../../src/WinMim.Native/winmim-seven-taskbar.wh.cpp"
#include <cstdio>
#include <string>
#include <vector>

static int g_failures = 0;

static void Check(bool cond, const char* name)
{
    if (!cond)
    {
        std::printf("FAIL: %s\n", name);
        ++g_failures;
    }
    else
    {
        std::printf("PASS: %s\n", name);
    }
}

int main()
{
    constexpr UINT kFrameChanged = SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED;

    // 1. Horizontal frame change with zeroed unused fields preserves height=40 and y=0.
    {
        WINDOWPOS wp{};
        wp.flags = kFrameChanged;
        RECT parent{ 0, 0, 160, 40 };
        RECT cur{ 155, 0, 160, 40 };
        WinMimAdjustShowDesktopWindowPos(wp, parent, cur, true, true, 96);
        Check((wp.flags & SWP_NOMOVE) == 0 && (wp.flags & SWP_NOSIZE) == 0
            && wp.x == 145 && wp.y == 0 && wp.cx == 15 && wp.cy == 40,
            "horiz frame change 160x40 preserves y=0 and cy=40");
    }

    // 2. Horizontal frame change when already aligned is a no-op (flags remain 0x37).
    {
        WINDOWPOS wp{};
        wp.flags = kFrameChanged;
        RECT parent{ 0, 0, 160, 40 };
        RECT cur{ 145, 0, 160, 40 };
        WinMimAdjustShowDesktopWindowPos(wp, parent, cur, true, true, 96);
        Check(wp.flags == kFrameChanged, "horiz frame change already aligned keeps flags 0x37");
    }

    // 3. Horizontal frame change preserves non-zero y=2 and height=40.
    {
        WINDOWPOS wp{};
        wp.flags = kFrameChanged;
        RECT parent{ 0, 0, 160, 44 };
        RECT cur{ 155, 2, 160, 42 };
        WinMimAdjustShowDesktopWindowPos(wp, parent, cur, true, true, 96);
        Check((wp.flags & SWP_NOMOVE) == 0 && (wp.flags & SWP_NOSIZE) == 0
            && wp.x == 145 && wp.y == 2 && wp.cx == 15 && wp.cy == 40,
            "horiz frame change preserves non-zero y=2 and cy=40");
    }

    // 4. Vertical frame change with zeroed unused fields preserves width=40 and x=0.
    {
        WINDOWPOS wp{};
        wp.flags = kFrameChanged;
        RECT parent{ 0, 0, 40, 160 };
        RECT cur{ 0, 155, 40, 160 };
        WinMimAdjustShowDesktopWindowPos(wp, parent, cur, true, false, 96);
        Check((wp.flags & SWP_NOMOVE) == 0 && (wp.flags & SWP_NOSIZE) == 0
            && wp.x == 0 && wp.y == 145 && wp.cx == 40 && wp.cy == 15,
            "vert frame change 40x160 preserves x=0 and cx=40");
    }

    // 5. Vertical frame change when already aligned is a no-op (flags remain 0x37).
    {
        WINDOWPOS wp{};
        wp.flags = kFrameChanged;
        RECT parent{ 0, 0, 40, 160 };
        RECT cur{ 0, 145, 40, 160 };
        WinMimAdjustShowDesktopWindowPos(wp, parent, cur, true, false, 96);
        Check(wp.flags == kFrameChanged, "vert frame change already aligned keeps flags 0x37");
    }

    // 6. Vertical frame change preserves non-zero x=3 and width=40.
    {
        WINDOWPOS wp{};
        wp.flags = kFrameChanged;
        RECT parent{ 0, 0, 46, 160 };
        RECT cur{ 3, 155, 43, 160 };
        WinMimAdjustShowDesktopWindowPos(wp, parent, cur, true, false, 96);
        Check((wp.flags & SWP_NOMOVE) == 0 && (wp.flags & SWP_NOSIZE) == 0
            && wp.x == 3 && wp.y == 145 && wp.cx == 40 && wp.cy == 15,
            "vert frame change preserves non-zero x=3 and cx=40");
    }

    // 7. Normal positioning, height change, 144 DPI, orientation switch, auto-hide/return.
    {
        WINDOWPOS wp{};
        wp.x = 155; wp.y = 0; wp.cx = 5; wp.cy = 80; wp.flags = 0;
        RECT parent{ 0, 0, 160, 80 };
        RECT cur{ 145, 0, 160, 40 };
        WinMimAdjustShowDesktopWindowPos(wp, parent, cur, true, true, 96);
        Check(wp.x == 145 && wp.y == 0 && wp.cx == 15 && wp.cy == 80,
            "horiz height change 40->80");

        WINDOWPOS wpDpi{};
        wpDpi.flags = kFrameChanged;
        RECT curDpi{ 155, 0, 160, 60 };
        RECT parentDpi{ 0, 0, 160, 60 };
        WinMimAdjustShowDesktopWindowPos(wpDpi, parentDpi, curDpi, true, true, 144);
        Check(wpDpi.cx == MulDiv(15, 144, 96) && wpDpi.cy == 60 && wpDpi.x == 160 - MulDiv(15, 144, 96),
            "144 DPI horizontal scaling");

        // Switch horizontal -> vertical -> horizontal
        RECT parent40{ 0, 0, 160, 40 };
        WINDOWPOS wpV{};
        wpV.x = 0; wpV.y = 150; wpV.cx = 64; wpV.cy = 10; wpV.flags = 0;
        RECT parentV{ 0, 0, 64, 160 };
        WinMimAdjustShowDesktopWindowPos(wpV, parentV, RECT{ 0, 0, 15, 40 }, true, false, 96);
        Check(wpV.x == 0 && wpV.y == 145 && wpV.cx == 64 && wpV.cy == 15,
            "switch horiz->vert 64x160");

        WINDOWPOS wpH{};
        wpH.x = 155; wpH.y = 0; wpH.cx = 5; wpH.cy = 40; wpH.flags = 0;
        WinMimAdjustShowDesktopWindowPos(wpH, parent40, RECT{ 0, 145, 64, 160 }, true, true, 96);
        Check(wpH.x == 145 && wpH.y == 0 && wpH.cx == 15 && wpH.cy == 40,
            "switch vert->horiz 160x40");

        // Auto-hide (empty/off-screen frame change) and return
        WINDOWPOS wpNoCur{};
        wpNoCur.flags = kFrameChanged;
        WinMimAdjustShowDesktopWindowPos(wpNoCur, parent40, RECT{}, false, true, 96);
        Check(wpNoCur.x == 145 && wpNoCur.y == 0 && wpNoCur.cx == 15 && wpNoCur.cy == 40,
            "missing current rect safely uses parent height=40");

        WINDOWPOS wpAutoHide{};
        wpAutoHide.x = 145; wpAutoHide.y = 38; wpAutoHide.cx = 15; wpAutoHide.cy = 40; wpAutoHide.flags = SWP_NOSIZE;
        WinMimAdjustShowDesktopWindowPos(wpAutoHide, parent40, RECT{ 145, 0, 160, 40 }, true, true, 96);
        Check(wpAutoHide.x == 145 && wpAutoHide.y == 38 && (wpAutoHide.flags & SWP_NOSIZE) != 0,
            "auto-hide slide preserves requested y=38 and SWP_NOSIZE");
    }

    // 8. TrayClock horizontal shift with SWP_NOMOVE preserves non-zero y=4.
    {
        WINDOWPOS wp{};
        wp.flags = SWP_NOMOVE | SWP_NOSIZE;
        RECT parent{ 0, 0, 160, 40 };
        RECT cur{ 90, 4, 150, 36 }; // w=60, right=150 > maxRight (160-15-2=143)
        WinMimAdjustTrayClockWindowPos(wp, parent, cur, true, true, 96);
        Check((wp.flags & SWP_NOMOVE) == 0 && wp.x == 83 && wp.y == 4 && (wp.flags & SWP_NOSIZE) != 0,
            "clock horiz shift preserves non-zero y=4");
    }

    // 9. TrayClock vertical shift with SWP_NOMOVE preserves non-zero x=2.
    {
        WINDOWPOS wp{};
        wp.flags = SWP_NOMOVE | SWP_NOSIZE;
        RECT parent{ 0, 0, 40, 160 };
        RECT cur{ 2, 110, 38, 150 }; // h=40, bottom=150 > maxBottom (160-15-2=143)
        WinMimAdjustTrayClockWindowPos(wp, parent, cur, true, false, 96);
        Check((wp.flags & SWP_NOMOVE) == 0 && wp.x == 2 && wp.y == 103 && (wp.flags & SWP_NOSIZE) != 0,
            "clock vert shift preserves non-zero x=2");
    }

    // 10. TrayClock non-overlapping keeps SWP_NOMOVE set.
    {
        WINDOWPOS wp{};
        wp.flags = SWP_NOMOVE | SWP_NOSIZE;
        RECT parent{ 0, 0, 160, 40 };
        RECT cur{ 80, 4, 140, 36 }; // right=140 <= 143
        WinMimAdjustTrayClockWindowPos(wp, parent, cur, true, true, 96);
        Check(wp.flags == (SWP_NOMOVE | SWP_NOSIZE),
            "clock non-overlapping keeps SWP_NOMOVE");
    }

    // 11. R402-03: Rotation horiz->vert with stale rect (145,0,160,40) and NOMOVE|NOSIZE|FRAMECHANGED.
    {
        WINDOWPOS wp{};
        wp.flags = SWP_NOMOVE | SWP_NOSIZE | SWP_FRAMECHANGED;
        RECT parent{ 0, 0, 64, 160 };
        RECT cur{ 145, 0, 160, 40 };
        WinMimAdjustShowDesktopWindowPos(wp, parent, cur, true, false, 96);
        Check((wp.flags & SWP_NOMOVE) == 0 && (wp.flags & SWP_NOSIZE) == 0
            && wp.x == 0 && wp.y == 145 && wp.cx == 64 && wp.cy == 15,
            "R402-03 rotation horiz->vert clamps stale rect into 64x160 bottom");
    }

    // 12. R402-03: Rotation vert->horiz with stale rect (0,145,64,160) and NOMOVE|NOSIZE|FRAMECHANGED.
    {
        WINDOWPOS wp{};
        wp.flags = SWP_NOMOVE | SWP_NOSIZE | SWP_FRAMECHANGED;
        RECT parent{ 0, 0, 160, 40 };
        RECT cur{ 0, 145, 64, 160 };
        WinMimAdjustShowDesktopWindowPos(wp, parent, cur, true, true, 96);
        Check((wp.flags & SWP_NOMOVE) == 0 && (wp.flags & SWP_NOSIZE) == 0
            && wp.x == 145 && wp.y == 0 && wp.cx == 15 && wp.cy == 40,
            "R402-03 rotation vert->horiz clamps stale rect into 160x40 right");
    }

    // 13. R402-03: Narrow rotation (stale 15px width inside 64x160 vertical parent).
    {
        WINDOWPOS wp{};
        wp.flags = SWP_NOMOVE | SWP_NOSIZE | SWP_FRAMECHANGED;
        RECT parent{ 0, 0, 64, 160 };
        RECT cur{ 25, 0, 40, 40 };
        WinMimAdjustShowDesktopWindowPos(wp, parent, cur, true, false, 96);
        Check((wp.flags & SWP_NOMOVE) == 0 && (wp.flags & SWP_NOSIZE) == 0
            && wp.x == 0 && wp.y == 145 && wp.cx == 64 && wp.cy == 15,
            "R402-03 narrow rotation expands stale 15px width to parent width 64");
    }

    // 14. R402-03: TrayClock stale perpendicular axis clamped on rotation.
    {
        WINDOWPOS wpH{};
        wpH.flags = SWP_NOMOVE | SWP_NOSIZE;
        WinMimAdjustTrayClockWindowPos(wpH, RECT{ 0, 0, 160, 40 }, RECT{ 90, 145, 150, 177 }, true, true, 96);
        Check((wpH.flags & SWP_NOMOVE) == 0 && wpH.x == 83 && wpH.y == 0,
            "R402-03 clock horiz clamps stale y=145 to 0");

        WINDOWPOS wpV{};
        wpV.flags = SWP_NOMOVE | SWP_NOSIZE;
        WinMimAdjustTrayClockWindowPos(wpV, RECT{ 0, 0, 40, 160 }, RECT{ 145, 110, 181, 150 }, true, false, 96);
        Check((wpV.flags & SWP_NOMOVE) == 0 && wpV.x == 0 && wpV.y == 103,
            "R402-03 clock vert clamps stale x=145 to 0");
    }

    // 15. R403-02: Clock after rotation without Peek overlap (exact Codex clock-test.cpp case + reverse + partial + inside).
    {
        WINDOWPOS wpV{};
        wpV.flags = SWP_NOMOVE | SWP_NOSIZE | SWP_FRAMECHANGED;
        WinMimAdjustTrayClockWindowPos(wpV, RECT{ 0, 0, 64, 160 }, RECT{ 83, 4, 143, 36 }, true, false, 96);
        Check((wpV.flags & SWP_NOMOVE) == 0 && (wpV.flags & SWP_NOSIZE) != 0 && wpV.x == 0 && wpV.y == 4,
            "R403-02 clock vert without Peek overlap clamps x=83 to 0 preserving y=4");

        WINDOWPOS wpH{};
        wpH.flags = SWP_NOMOVE | SWP_NOSIZE | SWP_FRAMECHANGED;
        WinMimAdjustTrayClockWindowPos(wpH, RECT{ 0, 0, 160, 40 }, RECT{ 2, 103, 62, 135 }, true, true, 96);
        Check((wpH.flags & SWP_NOMOVE) == 0 && (wpH.flags & SWP_NOSIZE) != 0 && wpH.x == 2 && wpH.y == 0,
            "R403-02 clock horiz without Peek overlap clamps y=103 to 0 preserving x=2");

        WINDOWPOS wpVP{};
        wpVP.flags = SWP_NOMOVE | SWP_NOSIZE | SWP_FRAMECHANGED;
        WinMimAdjustTrayClockWindowPos(wpVP, RECT{ 0, 0, 64, 160 }, RECT{ 40, 4, 100, 36 }, true, false, 96);
        Check((wpVP.flags & SWP_NOMOVE) == 0 && wpVP.x == 0 && wpVP.y == 4,
            "R403-02 clock vert partial X overhang clamps x=40 to 0");

        WINDOWPOS wpHP{};
        wpHP.flags = SWP_NOMOVE | SWP_NOSIZE | SWP_FRAMECHANGED;
        WinMimAdjustTrayClockWindowPos(wpHP, RECT{ 0, 0, 160, 40 }, RECT{ 10, 20, 70, 52 }, true, true, 96);
        Check((wpHP.flags & SWP_NOMOVE) == 0 && wpHP.x == 10 && wpHP.y == 0,
            "R403-02 clock horiz partial Y overhang clamps y=20 to 0");

        WINDOWPOS wpOk{};
        wpOk.flags = SWP_NOMOVE | SWP_NOSIZE | SWP_FRAMECHANGED;
        WinMimAdjustTrayClockWindowPos(wpOk, RECT{ 0, 0, 64, 160 }, RECT{ 2, 4, 62, 36 }, true, false, 96);
        Check((wpOk.flags & SWP_NOMOVE) != 0 && (wpOk.flags & SWP_NOSIZE) != 0,
            "R403-02 clock vert already inside keeps SWP_NOMOVE");
    }

    // 16. R404-03: Button visual state, slot width, 24->32px icon scaling, and initial 5px->15px Show Desktop resize.
    {
        Check(WinMimComputeTaskButtonState(true, false, false, false) == WinMimButtonVisualState::PinnedNormal,
            "R404-03 pinned normal state");
        Check(WinMimComputeTaskButtonState(true, false, true, false) == WinMimButtonVisualState::PinnedHot,
            "R404-03 pinned hot state");
        Check(WinMimComputeTaskButtonState(false, false, false, false) == WinMimButtonVisualState::RunningNormal,
            "R404-03 running normal state");
        Check(WinMimComputeTaskButtonState(false, true, false, false) == WinMimButtonVisualState::ActiveNormal,
            "R404-03 active normal state");
        Check(WinMimComputeTaskButtonState(false, true, true, false) == WinMimButtonVisualState::ActiveHot,
            "R404-03 active hot state");
        Check(WinMimComputeTaskButtonState(false, true, true, true) == WinMimButtonVisualState::ActivePressed,
            "R404-03 active pressed state");

        Check(WinMimComputeTaskButtonSlotWidth(96, true) == 56,
            "408 large icon slot width is 56px at 96 DPI (61px pitch with 5px gap)");
        Check(WinMimComputeTaskButtonSlotWidth(144, true) == 84,
            "408 large icon slot width scales to 84px at 144 DPI");
        Check(WinMimComputeTaskButtonSlotWidth(96, false) == 44,
            "R404-03 small icon slot width stays 44px at 96 DPI");

        int dx = 0, dy = 0, nw = 0, nh = 0;
        Check(WinMimComputeScaledIconTarget(24, 24, 96, true, dx, dy, nw, nh)
            && dx == -4 && dy == -4 && nw == 32 && nh == 32,
            "R404-03 24x24 large taskbar icon scales centered to 32x32 at 96 DPI");
        Check(!WinMimComputeScaledIconTarget(16, 16, 96, true, dx, dy, nw, nh),
            "R404-03 16x16 icon is not upscaled");
        Check(!WinMimComputeScaledIconTarget(24, 24, 96, false, dx, dy, nw, nh),
            "R404-03 small-icons mode does not upscale 24x24");
        Check(!WinMimComputeScaledIconTarget(32, 32, 96, true, dx, dy, nw, nh),
            "R404-03 32x32 icon stays unchanged");
        Check(WinMimComputeScaledIconTarget(36, 36, 144, true, dx, dy, nw, nh)
            && dx == -6 && dy == -6 && nw == 48 && nh == 48,
            "R404-03 36x36 icon scales centered to 48x48 at 144 DPI");

        // Initial apply: 5px Show Desktop button expands to 15px on frame change.
        WINDOWPOS wpInit{};
        wpInit.flags = kFrameChanged;
        WinMimAdjustShowDesktopWindowPos(wpInit, RECT{ 0, 0, 1024, 40 }, RECT{ 1019, 0, 1024, 40 }, true, true, 96);
        Check((wpInit.flags & SWP_NOMOVE) == 0 && (wpInit.flags & SWP_NOSIZE) == 0
            && wpInit.x == 1009 && wpInit.cx == 15 && wpInit.y == 0 && wpInit.cy == 40,
            "R404-03 first apply expands 5px Show Desktop (x=1019) to 15px (x=1009)");

        // 408: TaskListThumbnailWnd 8px floating gap from taskbar work area on all 4 edges.
        WINDOWPOS wpBot{};
        wpBot.x = 157; wpBot.y = 541; wpBot.cx = 234; wpBot.cy = 187; wpBot.flags = SWP_NOZORDER;
        WinMimAdjustThumbnailFlyoutPos(wpBot, RECT{ 0, 0, 1024, 728 }, RECT{}, false, 96);
        Check(wpBot.y == 533 && wpBot.x == 157 && (wpBot.flags & SWP_NOMOVE) == 0,
            "408 thumbnail docked at bottom shifts up 8px (y=541 -> 533)");

        WINDOWPOS wpTop{};
        wpTop.x = 157; wpTop.y = 40; wpTop.cx = 234; wpTop.cy = 187; wpTop.flags = SWP_NOZORDER;
        WinMimAdjustThumbnailFlyoutPos(wpTop, RECT{ 0, 40, 1024, 768 }, RECT{}, false, 96);
        Check(wpTop.y == 48 && wpTop.x == 157,
            "408 thumbnail docked at top shifts down 8px (y=40 -> 48)");

        WINDOWPOS wpLeft{};
        wpLeft.x = 64; wpLeft.y = 200; wpLeft.cx = 234; wpLeft.cy = 187; wpLeft.flags = SWP_NOZORDER;
        WinMimAdjustThumbnailFlyoutPos(wpLeft, RECT{ 64, 0, 1024, 768 }, RECT{}, false, 96);
        Check(wpLeft.x == 72 && wpLeft.y == 200,
            "408 thumbnail docked at left shifts right 8px (x=64 -> 72)");

        WINDOWPOS wpRight{};
        wpRight.x = 726; wpRight.y = 200; wpRight.cx = 234; wpRight.cy = 187; wpRight.flags = SWP_NOZORDER;
        WinMimAdjustThumbnailFlyoutPos(wpRight, RECT{ 0, 0, 960, 768 }, RECT{}, false, 96);
        Check(wpRight.x == 718 && wpRight.y == 200,
            "408 thumbnail docked at right shifts left 8px (x=726 -> 718)");

        WINDOWPOS wpSpaced{};
        wpSpaced.flags = SWP_NOMOVE | SWP_NOSIZE;
        WinMimAdjustThumbnailFlyoutPos(wpSpaced, RECT{ 0, 0, 1024, 728 }, RECT{ 157, 533, 391, 720 }, true, 96);
        Check((wpSpaced.flags & SWP_NOMOVE) != 0,
            "408 thumbnail already 8px from bottom keeps SWP_NOMOVE");

        // 411: Reject wide/full-screen TaskListThumbnailWnd host (1024x246); accept real TaskListOverlayWnd card (213x196).
        Check(!WinMimIsEligibleThumbnailBlurRect(RECT{ 0, 482, 1024, 728 }, RECT{ 0, 0, 1024, 768 }),
            "411 rejects 1024x246 TaskListThumbnailWnd host from blur/region");
        Check(WinMimIsEligibleThumbnailBlurRect(RECT{ 170, 532, 383, 728 }, RECT{ 0, 0, 1024, 768 }),
            "411 accepts 213x196 TaskListOverlayWnd card for blur/region");
        WINDOWPOS wpOverlay{};
        wpOverlay.x = 0; wpOverlay.y = 482; wpOverlay.cx = 1024; wpOverlay.cy = 246; wpOverlay.flags = SWP_NOZORDER;
        WinMimAdjustThumbnailFlyoutPos(wpOverlay, RECT{ 0, 0, 1024, 728 }, RECT{}, false, 96);
        Check(wpOverlay.x == 0 && wpOverlay.y == 482,
            "411 WinMimAdjustThumbnailFlyoutPos never shifts 1024x246 wide TaskListThumbnailWnd host");

        // 411: Non-accumulating +3px task list leading gap (restores exact 90/151/212 pinned centers).
        WINDOWPOS wpTask{};
        wpTask.x = 0; wpTask.y = 0; wpTask.cx = 800; wpTask.cy = 40; wpTask.flags = SWP_NOZORDER;
        WinMimAdjustTaskListWindowPos(wpTask, RECT{}, false, true, 96);
        Check(wpTask.x == 3 && wpTask.cx == 787,
            "411 task list shifts x=0 -> 3 and shrinks cx by 10+3=13");
        WINDOWPOS wpTaskRepeat{};
        wpTaskRepeat.x = 3; wpTaskRepeat.y = 0; wpTaskRepeat.cx = 787; wpTaskRepeat.cy = 40; wpTaskRepeat.flags = SWP_NOZORDER;
        WinMimAdjustTaskListWindowPos(wpTaskRepeat, RECT{}, false, true, 96);
        Check(wpTaskRepeat.x == 3,
            "411 task list +3px leading gap does not accumulate on repeat layout");

        // 412: TrayNotifyWnd idempotently expands for Button+SysPager+Clock+gap+ShowDesktop (159px) and keeps right edge flush at 1024.
        Check(WinMimComputeTrayNotifyMinWidth(72, 70, 96) == 159,
            "412 WinMimComputeTrayNotifyMinWidth computes 72+70+2+15 = 159px at 96 DPI");
        Check(WinMimComputeTrayNotifyMinWidth(0, 70, 96) == 0,
            "412 WinMimComputeTrayNotifyMinWidth returns 0 when leftUsedPx is missing");

        WINDOWPOS wpNotify{};
        wpNotify.x = 877; wpNotify.y = 0; wpNotify.cx = 147; wpNotify.cy = 40; wpNotify.flags = SWP_NOZORDER;
        WinMimAdjustTrayNotifyWindowPos(wpNotify, RECT{ 0, 0, 1024, 40 }, RECT{ 877, 0, 1024, 40 }, true, true, 96, 159);
        Check(wpNotify.cx == 159 && wpNotify.x == 865 && (wpNotify.x + wpNotify.cx) == 1024,
            "412 TrayNotifyWnd expands 147 -> 159 flush at 865..1024");

        WINDOWPOS wpNotifyRepeat{};
        wpNotifyRepeat.x = 865; wpNotifyRepeat.y = 0; wpNotifyRepeat.cx = 159; wpNotifyRepeat.cy = 40; wpNotifyRepeat.flags = SWP_NOZORDER;
        WinMimAdjustTrayNotifyWindowPos(wpNotifyRepeat, RECT{ 0, 0, 1024, 40 }, RECT{ 865, 0, 1024, 40 }, true, true, 96, 159);
        Check(wpNotifyRepeat.cx == 159 && wpNotifyRepeat.x == 865 && (wpNotifyRepeat.x + wpNotifyRepeat.cx) == 1024,
            "412 TrayNotifyWnd expansion is idempotent on repeat layout");

        WINDOWPOS wpNotifyOverhang{};
        wpNotifyOverhang.x = 862; wpNotifyOverhang.y = 0; wpNotifyOverhang.cx = 168; wpNotifyOverhang.cy = 40; wpNotifyOverhang.flags = SWP_NOZORDER;
        WinMimAdjustTrayNotifyWindowPos(wpNotifyOverhang, RECT{ 0, 0, 1024, 40 }, RECT{ 862, 0, 1030, 40 }, true, true, 96, 159);
        Check(wpNotifyOverhang.cx == 168 && wpNotifyOverhang.x == 856 && (wpNotifyOverhang.x + wpNotifyOverhang.cx) == 1024,
            "412 TrayNotifyWnd shifts overhanging 862..1030 to 856..1024");

        // 412: Clock obeys minLeftPx (SysPager right = 72) so date is never clipped or overlapped.
        WINDOWPOS wpClockOverlap{};
        wpClockOverlap.x = 60; wpClockOverlap.y = 0; wpClockOverlap.cx = 70; wpClockOverlap.cy = 40; wpClockOverlap.flags = SWP_NOZORDER;
        WinMimAdjustTrayClockWindowPos(wpClockOverlap, RECT{ 0, 0, 159, 40 }, RECT{ 60, 0, 130, 40 }, true, true, 96, 72);
        Check(wpClockOverlap.x == 72 && (wpClockOverlap.x + wpClockOverlap.cx) == 142,
            "412 TrayClock shifts right from 60 -> 72 to clear SysPager without overlapping Show Desktop");

        // 411: Clamp overhanging TrayNotifyWnd client rect (168px from x=862) to visible tray right (162px -> screen 1009..1024).
        RECT rcClamped = WinMimClampRectToVisibleTray(RECT{ 0, 0, 168, 40 }, 162, true);
        Check(rcClamped.right == 162 && rcClamped.bottom == 40,
            "411 WinMimClampRectToVisibleTray clamps overhanging parent right 168 -> 162");
        WINDOWPOS wpShowClamped{};
        wpShowClamped.x = 153; wpShowClamped.y = 0; wpShowClamped.cx = 15; wpShowClamped.cy = 40; wpShowClamped.flags = SWP_NOZORDER;
        WinMimAdjustShowDesktopWindowPos(wpShowClamped, rcClamped, RECT{ 153, 0, 168, 40 }, true, true, 96);
        Check(wpShowClamped.x == 147 && wpShowClamped.cx == 15,
            "411 Show Desktop placed in clamped TrayNotify lands at x=147..162 (screen 1009..1024)");

        // 410: Slightly non-square intrinsic icon (23x21) scales centered to 32x32.
        {
            int dx = 0, dy = 0, nw = 0, nh = 0;
            bool ok = WinMimComputeScaledIconTarget(23, 21, 96, true, dx, dy, nw, nh);
            Check(ok && nw == 32 && nh == 32 && dx == -4 && dy == -5,
                "410 23x21 Notepad icon scales centered to 32x32 at 96 DPI");
        }
    }

    // 17. P1-1: Static source audit for unload lifetime & subclass safety in winmim-seven-taskbar.wh.cpp.
    {
        FILE* f = std::fopen("../../src/WinMim.Native/winmim-seven-taskbar.wh.cpp", "rb");
        if (!f)
            f = std::fopen("src/WinMim.Native/winmim-seven-taskbar.wh.cpp", "rb");
        Check(f != nullptr, "P1-1 opened winmim-seven-taskbar.wh.cpp for unload audit");
        if (f)
        {
            std::fseek(f, 0, SEEK_END);
            long sz = std::ftell(f);
            std::fseek(f, 0, SEEK_SET);
            std::string src(static_cast<size_t>(sz > 0 ? sz : 0), '\0');
            if (sz > 0)
                std::fread(src.data(), 1, src.size(), f);
            std::fclose(f);

            auto uninitPos = src.find("void Wh_ModUninit(void)");
            auto uninitBody = uninitPos != std::string::npos ? src.substr(uninitPos) : std::string();
            Check(!uninitBody.empty()
                && uninitBody.find("InvalidateTaskbarOnUnload();") != std::string::npos
                && uninitBody.find("RefreshTaskbarLayout();") == std::string::npos,
                "P1-1 Wh_ModUninit calls InvalidateTaskbarOnUnload and never RefreshTaskbarLayout");
            Check(!uninitBody.empty()
                && uninitBody.find("WaitForSingleObject(g_deferredThread, INFINITE);") != std::string::npos,
                "P1-1 Wh_ModUninit joins deferred thread with INFINITE");

            auto workerPos = src.find("DeferredLayoutThreadProc(LPVOID)");
            auto workerEnd = workerPos != std::string::npos ? src.find("void Wh_ModAfterInit", workerPos) : std::string::npos;
            auto workerBody = (workerPos != std::string::npos && workerEnd != std::string::npos)
                ? src.substr(workerPos, workerEnd - workerPos)
                : std::string();
            Check(!workerBody.empty()
                && workerBody.find("PostMessageW(") != std::string::npos
                && workerBody.find("RefreshTaskbarLayout(") == std::string::npos
                && workerBody.find("SetWindowPos(") == std::string::npos
                && workerBody.find("SendMessage") == std::string::npos,
                "P1-1 DeferredLayoutThreadProc is non-blocking and only calls PostMessageW");

            auto checkGuard = [&](const char* sig, const char* label) {
                auto p = src.find(sig);
                auto body = p != std::string::npos ? src.substr(p, 260) : std::string();
                Check(body.find("g_unloading.load(std::memory_order_acquire)") != std::string::npos, label);
            };
            checkGuard("static void SubclassLayoutWindowIfNew(", "P1-1 SubclassLayoutWindowIfNew checks g_unloading");
            checkGuard("static void SubclassShowDesktopIfNew(", "P1-1 SubclassShowDesktopIfNew checks g_unloading");
            checkGuard("static void SubclassTaskListIfNew(HWND hList)\n", "P1-1 SubclassTaskListIfNew checks g_unloading");
            checkGuard("static void SubclassTrayHierarchy(", "P1-1 SubclassTrayHierarchy checks g_unloading");
            checkGuard("static void SubclassThumbnailWindowIfNew(HWND hWnd)\n", "408 SubclassThumbnailWindowIfNew checks g_unloading");
            checkGuard("static void ApplyAeroPopupFrame(", "P1-1 ApplyAeroPopupFrame checks g_unloading");
            Check(!uninitBody.empty()
                && uninitBody.find("thumbnails.swap(g_subclassedThumbnails);") != std::string::npos
                && uninitBody.find("overlayRegions.swap(g_overlayRegions);") != std::string::npos
                && uninitBody.find("RemoveWindowSubclassFromAnyThread(hThumb, TaskListThumbnailSubclassProc);") != std::string::npos
                && uninitBody.find("if (st.regionApplied && IsWindow(hOverlay))") != std::string::npos
                && uninitBody.find("kWinMimDestroyLangBarMsg") != std::string::npos
                && uninitBody.find("allLangDestroyed") != std::string::npos
                && uninitBody.find("UnregisterClassW(kLangBarClassName") != std::string::npos
                && uninitBody.find("KillTimer(hLang, kLangBarTimerId);") != std::string::npos
                && uninitBody.find("kWinMimDestroyPreviewRimMsg") != std::string::npos
                && uninitBody.find("UnregisterClassW(kPreviewRimClassName") != std::string::npos
                && uninitBody.find("st.accentApplied") == std::string::npos,
                "413 Wh_ModUninit restores own overlay regions without mutating WCA and destroys LangBar & PreviewRim on owner thread");

            Check(src.find("SetClassLongPtrW(hWnd, GCL_STYLE") == std::string::npos,
                "410 never mutates class-wide GCL_STYLE (CS_DROPSHADOW) on Explorer overlay class");

            auto compPos = src.find("static bool IsCompositionLightTargetClass(");
            auto compEnd = compPos != std::string::npos ? src.find("static bool IsThumbnailDiagClass(", compPos) : std::string::npos;
            auto compBody = (compPos != std::string::npos && compEnd != std::string::npos) ? src.substr(compPos, compEnd - compPos) : std::string();
            Check(!compBody.empty()
                && compBody.find("TaskListOverlayWnd") != std::string::npos
                && compBody.find("TaskListThumbnailWnd") == std::string::npos,
                "410 IsCompositionLightTargetClass targets ONLY TaskListOverlayWnd (never wide TaskListThumbnailWnd)");

            auto wcaPos = src.find("SetWindowCompositionAttribute_hook(");
            auto wcaEnd = wcaPos != std::string::npos ? src.find("OpenThemeData_hook(", wcaPos) : std::string::npos;
            auto wcaBody = (wcaPos != std::string::npos && wcaEnd != std::string::npos) ? src.substr(wcaPos, wcaEnd - wcaPos) : std::string();
            Check(!wcaBody.empty()
                && wcaBody.find("ACCENT_ENABLE_ACRYLICBLURBEHIND") == std::string::npos
                && wcaBody.find("SubclassThumbnailWindowIfNew") != std::string::npos
                && wcaBody.find("Wh_Log(") != std::string::npos,
                "413 WCA hook logs diagnostics and subclasses overlay without forcing acrylic blur onto content HWND");

            auto applyPos = src.find("static void ApplyOverlayRoundedRegion(");
            auto applyEnd = applyPos != std::string::npos ? src.find("static LRESULT CALLBACK TaskListThumbnailSubclassProc(", applyPos) : std::string::npos;
            auto applyBody = (applyPos != std::string::npos && applyEnd != std::string::npos) ? src.substr(applyPos, applyEnd - applyPos) : std::string();
            Check(!applyBody.empty()
                && applyBody.find("ACCENT_ENABLE_ACRYLICBLURBEHIND") == std::string::npos
                && applyBody.find("SetWindowCompositionAttribute_orig") == std::string::npos
                && applyBody.find("ApplyRoundedRegionToRect") != std::string::npos,
                "413 ApplyOverlayRoundedRegion applies rounded clipping without forcing acrylic blur onto TaskListOverlayWnd");

            Check(src.find("origRegionSaved") != std::string::npos
                && src.find("if (rgnRet != 0)") != std::string::npos
                && src.find("ActivateKeyboardLayoutViaTsf") != std::string::npos
                && src.find("RestoreTargetForegroundAndFocus") != std::string::npos
                && src.find("WinMimSevenPreviewRim") != std::string::npos,
                "413 tracks origRegionSaved separately from regionApplied, adds TSF/foreground restore, and uses WinMimSevenPreviewRim");

            auto subPopPos = src.find("static void SubclassExistingPopups()");
            auto subPopEnd = subPopPos != std::string::npos ? src.find("BOOL Wh_ModInit", subPopPos) : std::string::npos;
            auto subPopBody = (subPopPos != std::string::npos && subPopEnd != std::string::npos) ? src.substr(subPopPos, subPopEnd - subPopPos) : std::string();
            Check(!subPopBody.empty()
                && subPopBody.find("TaskListOverlayWnd") != std::string::npos
                && subPopBody.find("TaskListThumbnailWnd") == std::string::npos
                && subPopBody.find("SubclassThumbnailWindowIfNew") != std::string::npos,
                "410 SubclassExistingPopups enumerates ONLY TaskListOverlayWnd (never wide TaskListThumbnailWnd)");

            // 411: Atom-safe CreateWindowExW_hook, EndPaint_hook, GdiAlphaBlend_hook, LangBar focus/lifecycle safety.
            auto cwPos = src.find("static void OnWindowCreated(");
            auto cwEnd = cwPos != std::string::npos ? src.find("struct WinMimRgba", cwPos) : std::string::npos;
            auto cwBody = (cwPos != std::string::npos && cwEnd != std::string::npos) ? src.substr(cwPos, cwEnd - cwPos) : std::string();
            Check(!cwBody.empty()
                && cwBody.find("GetClassNameW(hWnd, cls, ARRAYSIZE(cls))") != std::string::npos
                && cwBody.find("CreateWindowInBand_hook") != std::string::npos
                && cwBody.find("((ULONG_PTR)lpClassName & ~(ULONG_PTR)0xFFFF)") == std::string::npos,
                "411 CreateWindowExW_hook uses GetClassNameW(hWnd) to catch ATOM-created TaskListOverlayWnd");

            Check(src.find("static BOOL WINAPI EndPaint_hook(") != std::string::npos
                && src.find("GetProcAddress(hUser32, \"EndPaint\")") != std::string::npos,
                "411 hooks EndPaint for DWM-safe overlay rim painting");

            auto tProcPos = src.find("static LRESULT CALLBACK TaskListThumbnailSubclassProc(");
            auto tProcEnd = tProcPos != std::string::npos ? src.find("static void SubclassThumbnailWindowIfNew(", tProcPos) : std::string::npos;
            auto tProcBody = (tProcPos != std::string::npos && tProcEnd != std::string::npos) ? src.substr(tProcPos, tProcEnd - tProcPos) : std::string();
            Check(!tProcBody.empty()
                && tProcBody.find("GetDC(hWnd)") == std::string::npos
                && tProcBody.find("tl_paintingOverlay = hWnd;") != std::string::npos
                && tProcBody.find("kWinMimOverlaySyncMsg") != std::string::npos,
                "411 TaskListThumbnailSubclassProc paints via EndPaint_hook (no post-WM_PAINT GetDC) and syncs visible overlays");

            Check(src.find("static BOOL WINAPI GdiAlphaBlend_hook(") != std::string::npos
                && src.find("tl_inOwnPaint") != std::string::npos
                && src.find("GetProcAddress(hGdi32, \"GdiAlphaBlend\")") != std::string::npos,
                "411 hooks GdiAlphaBlend guarded by tl_inOwnPaint to scale 32bpp taskbar icons to 32x32");

            auto lbPos = src.find("static LRESULT CALLBACK WinMimLangBarProc(");
            auto lbEnd = lbPos != std::string::npos ? src.find("static void EnsureLangBarWindowForTray(", lbPos) : std::string::npos;
            auto lbBody = (lbPos != std::string::npos && lbEnd != std::string::npos) ? src.substr(lbPos, lbEnd - lbPos) : std::string();
            Check(!lbBody.empty()
                && lbBody.find("return MA_NOACTIVATE;") != std::string::npos
                && lbBody.find("WM_CONTEXTMENU") != std::string::npos
                && lbBody.find("kWinMimDestroyLangBarMsg") != std::string::npos
                && lbBody.find("DrawThemeParentBackground(hWnd, hdc, &rc);") != std::string::npos
                && lbBody.find("= GetDC(") == std::string::npos
                && lbBody.find("BitBlt(") == std::string::npos,
                "411 WinMimLangBarProc uses MA_NOACTIVATE, suppresses context menu, destroys on owner thread, and uses DrawThemeParentBackground");

            Check(src.find("GetGUIThreadInfo(tid, &gti)") != std::string::npos,
                "411 CycleRealKeyboardLayout targets focused child HWND via GetGUIThreadInfo");

            // 412: WinEvent overlay discovery, thread-safe teardown, LangBar/tray overlap deferred triggers, CreateWindowInBand hooks.
            auto evPos = src.find("static void CALLBACK OverlayWinEventProc(");
            auto evEnd = evPos != std::string::npos ? src.find("static void EnsureOverlayWinEventHook(", evPos) : std::string::npos;
            auto evBody = (evPos != std::string::npos && evEnd != std::string::npos) ? src.substr(evPos, evEnd - evPos) : std::string();
            Check(!evBody.empty()
                && evBody.find("IsCompositionLightTargetClass(hWnd)") != std::string::npos
                && evBody.find("WinMimIsEligibleThumbnailBlurRect") != std::string::npos
                && evBody.find("SyncPairedThumbnailAndRim") != std::string::npos
                && evBody.find("HidePreviewRim") != std::string::npos
                && evBody.find("tl_inOverlayEvent") != std::string::npos,
                "413 OverlayWinEventProc syncs paired thumbnail/rim, hides rim on close, and guards recursion");

            Check(src.find("SetWinEventHook(") != std::string::npos
                && src.find("UnhookWinEvent(g_overlayEventHook)") != std::string::npos
                && src.find("kWinMimCleanupOverlayHookMsg") != std::string::npos
                && src.find("NeedsLangBarSync(hMain)") != std::string::npos
                && src.find("NeedsTrayNonOverlapFix(hMain)") != std::string::npos
                && src.find("CreateWindowInBand") != std::string::npos
                && src.find("WinMimComputeTrayNotifyMinWidth") != std::string::npos,
                "412 registers/cleans up WinEventHook on owner thread, hooks CreateWindowInBand, and triggers LangBar/tray sync");
        }
    }

    // 18. 413: Paired TaskListThumbnailWnd shift & Aero preview rim pixel verification.
    {
        RECT mon{ 0, 0, 1024, 768 };
        RECT work{ 0, 0, 1024, 728 };
        RECT thumb{ 0, 482, 1024, 728 };
        RECT thumbRgn{ 169, 50, 382, 246 };
        RECT overlay{ 169, 524, 382, 720 };
        int newY = 0;
        RECT relCard{};
        Check(WinMimComputePairedThumbShift(overlay, thumb, thumbRgn, mon, work, 96, newY, relCard)
            && newY == 474
            && relCard.left == 169 && relCard.top == 50 && relCard.right == 382 && relCard.bottom == 246,
            "413 WinMimComputePairedThumbShift shifts paired TaskListThumbnailWnd up 8px (482->474)");

        // Idempotent when already aligned.
        RECT thumbAligned{ 0, 474, 1024, 720 };
        int newY2 = 0;
        RECT relCard2{};
        Check(WinMimComputePairedThumbShift(overlay, thumbAligned, thumbRgn, mon, work, 96, newY2, relCard2)
            && newY2 == 474,
            "413 WinMimComputePairedThumbShift is idempotent when already aligned");

        // Rejects wide unclipped 1024x246 region.
        RECT wideRgn{ 0, 0, 1024, 246 };
        int newYWide = 0;
        RECT relWide{};
        Check(!WinMimComputePairedThumbShift(overlay, thumb, wideRgn, mon, work, 96, newYWide, relWide),
            "413 WinMimComputePairedThumbShift rejects wide unclipped 1024x246 region");

        // 414: WinMimComputePreviewRimBounds expands matched 231x184 [160,536,391,720] -> 235x188 [157,532,392,720] (center -1) with local shadow margins.
        {
            RECT matchedOverlay{ 160, 536, 391, 720 };
            RECT cardRc{}, winRc{};
            int padX = 0, padTop = 0, padBottom = 0;
            WinMimComputePreviewRimBounds(matchedOverlay, 96, cardRc, winRc, padX, padTop, padBottom);
            Check(cardRc.left == 157 && cardRc.top == 532 && cardRc.right == 392 && cardRc.bottom == 720
                && (cardRc.right - cardRc.left) == 235 && (cardRc.bottom - cardRc.top) == 188
                && padX == 13 && padTop == 12 && padBottom == 8
                && winRc.left == 144 && winRc.top == 520 && winRc.right == 405 && winRc.bottom == 728,
                "414 WinMimComputePreviewRimBounds expands 231x184 -> 235x188 (center -1) and reserves 13/12/8 shadow");
        }

        // 414: WinMimAdjustJumpListPos shifts narrow Jump List up 8px and rejects full-screen Start.
        {
            WINDOWPOS wpJl{};
            wpJl.x = 137; wpJl.y = 610; wpJl.cx = 272; wpJl.cy = 118; wpJl.flags = SWP_NOZORDER;
            bool shifted = WinMimAdjustJumpListPos(wpJl, work, RECT{}, false, 96);
            Check(shifted && wpJl.y == 602 && (wpJl.y + wpJl.cy) == 720,
                "414 WinMimAdjustJumpListPos shifts Jump List bottom 728 -> 720 (8px gap)");

            WINDOWPOS wpJlDone{};
            wpJlDone.x = 137; wpJlDone.y = 602; wpJlDone.cx = 272; wpJlDone.cy = 118; wpJlDone.flags = SWP_NOZORDER;
            Check(!WinMimAdjustJumpListPos(wpJlDone, work, RECT{}, false, 96),
                "414 WinMimAdjustJumpListPos is idempotent when already at 8px gap");

            WINDOWPOS wpStart{};
            wpStart.x = 0; wpStart.y = 0; wpStart.cx = 1024; wpStart.cy = 728; wpStart.flags = SWP_NOZORDER;
            Check(!WinMimAdjustJumpListPos(wpStart, work, RECT{}, false, 96),
                "414 WinMimAdjustJumpListPos ignores full-screen Start window");
        }

        // 414: Render WinMimSevenPreviewRim pixels for matched 231x184 + expandL=3,R=1,T=4 + shadow 13/12/8.
        const int padX = 13, padTop = 12, padBottom = 8;
        const int expandL = 3, expandR = 1, expandT = 4;
        const int cardW = 235, cardH = 188;
        const int w = cardW + padX * 2;
        const int h = cardH + padTop + padBottom;
        std::vector<DWORD> px(static_cast<size_t>(w) * static_cast<size_t>(h), 0xFFFFFFFF);
        WinMimRenderAeroPreviewRimPixels(px.data(), w, h, padX, padTop, padBottom, 96, expandL, expandR, expandT);

        auto alphaAt = [&](int x, int y) -> BYTE {
            return static_cast<BYTE>((px[static_cast<size_t>(y) * w + x] >> 24) & 0xFF);
        };
        auto rgbAt = [&](int x, int y) -> DWORD {
            return px[static_cast<size_t>(y) * w + x] & 0x00FFFFFF;
        };

        const int ox0 = padX + expandL;
        const int oy0 = padTop + expandT;
        const int ox1 = w - padX - expandR;
        const int oy1 = h - padBottom;
        // Live thumbnail cutout interior must be strictly 0x00000000 (100% sharp).
        bool cutoutClean = true;
        for (int y = oy0 + 48; y < oy1 - 28; ++y)
        {
            for (int x = ox0 + 20; x < ox1 - 24; ++x)
            {
                if (px[static_cast<size_t>(y) * w + x] != 0)
                {
                    cutoutClean = false;
                    break;
                }
            }
            if (!cutoutClean)
                break;
        }
        Check(cutoutClean, "414 WinMimRenderAeroPreviewRimPixels keeps thumbnail cutout strictly transparent (0x00000000)");
        Check(alphaAt(padX, padTop) < 128, "414 rounded corner (padX, padTop) is clipped/soft shadow");
        Check(alphaAt(padX + cardW / 2, padTop) == 242 && alphaAt(padX + cardW / 2, padTop + 1) == 230,
            "415 outer #3D4A58 rim (alpha=242) and inner #D1E6FC bevel (alpha=230)");
        DWORD outerP = rgbAt(padX + cardW / 2, padTop);
        DWORD innerP = rgbAt(padX + cardW / 2, padTop + 1);
        Check(((outerP >> 16) & 0xFF) < ((innerP >> 16) & 0xFF)
            && ((outerP >> 8) & 0xFF) < ((innerP >> 8) & 0xFF)
            && (outerP & 0xFF) < (innerP & 0xFF),
            "415 outer perimeter (#3D4A58) is darker than bright inner bevel (#D1E6FC)");
        // 415: Continuous uniform header glass with zero title-box discontinuity across x=366->367 (screen coords).
        const int hdrY = oy0 + 18;
        DWORD hdrLeft = px[static_cast<size_t>(hdrY) * w + (ox0 + 40)];
        DWORD hdrRight = px[static_cast<size_t>(hdrY) * w + (ox1 - 24)];
        DWORD hdrEdge = px[static_cast<size_t>(hdrY) * w + (ox1 - 12)];
        Check(hdrLeft == hdrRight && hdrRight == hdrEdge && ((hdrLeft >> 24) & 0xFF) == 140,
            "415 WinMimRenderAeroPreviewRimPixels renders continuous uniform header glass with zero title-box seam");
        // Bottom 8px shadow gradient fades from dark near card bottom to lighter near taskbar.
        BYTE shTop = alphaAt(padX + cardW / 2, padTop + cardH);
        BYTE shBot = alphaAt(padX + cardW / 2, h - 1);
        Check(shTop >= 140 && shBot > 20 && shTop > shBot,
            "415 bottom 8px local shadow fades smoothly from dark (#4E5052 range) to light (#C7CBD0 range)");
        // Side shadow exists and fades outward.
        Check(alphaAt(padX - 1, padTop + cardH / 2) > alphaAt(1, padTop + cardH / 2),
            "415 side shadow fades outward across 13px margin");
        // Bottom sky-blue glass margin and 1px thumbnail inner border (+1px right, -1px top vs 414).
        BYTE botA = alphaAt(padX + cardW / 2, oy1 - 8);
        DWORD botP = rgbAt(padX + cardW / 2, oy1 - 8);
        Check(botA >= 200 && (botP & 0xFF) > ((botP >> 16) & 0xFF),
            "415 bottom card margin renders bright sky-blue Aero glass (#A9CCEE range)");
        Check(alphaAt(ox0 + 13, oy0 + 50) == 220 && px[static_cast<size_t>(oy0 + 50) * w + (ox0 + 14)] == 0,
            "416 1px dark Aero thumbnail inner border left edge (cutL = ox0 + 14)");
        Check(alphaAt(ox1 - 17, oy0 + 50) == 220 && px[static_cast<size_t>(oy0 + 50) * w + (ox1 - 18)] == 0,
            "416 1px dark Aero thumbnail inner border right edge (cutR = ox1 - 17)");
        Check(alphaAt(ox0 + 40, oy0 + 35) == 220 && px[static_cast<size_t>(oy0 + 36) * w + (ox0 + 40)] == 0,
            "416 1px dark Aero thumbnail inner border single top edge at oy0+35 (cutT = oy0 + 36, screen y=571)");
        Check(alphaAt(ox0 + 40, oy1 - 19) == 220 && px[static_cast<size_t>(oy1 - 20) * w + (ox0 + 40)] == 0
            && alphaAt(ox0 + 40, oy1 - 18) != 220,
            "416 1px dark Aero thumbnail inner border bottom edge raised to oy1-19 (cutB = oy1 - 19, screen y=701)");

        // 416: WinMimComputeJumpListLayout exact 298x92 (x=126..423, y=628..719, gap=8, row centers 651/674/696, iconCx=151, textLx=165).
        {
            RECT btn{ 245, 728, 304, 768 };
            RECT jCard{}, jWin{};
            int jPadX = 0, jPadTop = 0, jPadBot = 0;
            WinMimComputeJumpListLayout(btn, work, 3, 96, jCard, jWin, jPadX, jPadTop, jPadBot);
            Check(jCard.left == 126 && jCard.right == 424 && (jCard.right - jCard.left) == 298
                && jCard.top == 628 && jCard.bottom == 720 && (jCard.bottom - jCard.top) == 92
                && jPadX == 10 && jPadTop == 8 && jPadBot == 8,
                "416 WinMimComputeJumpListLayout places 298x92 Jump List at x=126..423, y=628..719 (gap=8)");
            RECT r0{}, r1{}, r2{};
            int ic0 = 0, tx0 = 0, ic1 = 0, tx1 = 0, ic2 = 0, tx2 = 0;
            WinMimComputeJumpListRowRect(jCard.left, jCard.top, 298, 0, 96, r0, ic0, tx0);
            WinMimComputeJumpListRowRect(jCard.left, jCard.top, 298, 1, 96, r1, ic1, tx1);
            WinMimComputeJumpListRowRect(jCard.left, jCard.top, 298, 2, 96, r2, ic2, tx2);
            int c0 = (r0.top + r0.bottom) / 2;
            int c1 = (r1.top + r1.bottom) / 2;
            int c2 = (r2.top + r2.bottom) / 2;
            Check(c0 == 651 && c1 == 674 && c2 == 696 && ic0 == 151 && (tx0 - jCard.left) == 39,
                "416 Jump List row centers 651/674/696, icon center x=151, text offset 39");

            const int jw = (jCard.right - jCard.left) + jPadX * 2;
            const int jh = (jCard.bottom - jCard.top) + jPadTop + jPadBot;
            std::vector<DWORD> jpx(static_cast<size_t>(jw) * static_cast<size_t>(jh), 0);
            WinMimRenderAeroJumpListBackgroundPixels(jpx.data(), jw, jh, jPadX, jPadTop, jPadBot, 96, 1, 3);
            auto jAt = [&](int x, int y) -> DWORD { return jpx[static_cast<size_t>(y) * jw + x]; };
            Check((jAt(jPadX + 200, jPadTop + 12) & 0x00FFFFFF) == 0xF1F5FB && ((jAt(jPadX + 200, jPadTop + 12) >> 24) & 0xFF) == 255,
                "416 Jump List top band exact #F1F5FB opaque");
            Check((jAt(jPadX + 200, jPadTop + 20) & 0x00FFFFFF) == 0xFEFEFF,
                "416 Jump List middle band exact #FEFEFF opaque");
            Check((jAt(jPadX + 200, jPadTop + 82) & 0x00FFFFFF) == 0xF0F5FB,
                "416 Jump List bottom band exact #F0F5FB opaque");
            Check((jAt(jPadX + 200, jPadTop + 46) & 0x00FFFFFF) == 0xD8E8FA,
                "416 Jump List hovered row renders #D8E8FA highlight pill");
            Check(((jAt(jPadX + 149, jPadTop + 92) >> 24) & 0xFF) > ((jAt(jPadX + 149, jh - 1) >> 24) & 0xFF),
                "416 Jump List bottom 8px local shadow fades smoothly outward");
        }

        // 416: WinMimRenderAeroOverflowRimPixels renders single Aero glass frame, transparent interior, local shadow.
        {
            const int oPadX = 10, oPadTop = 8, oPadBot = 8, oFrame = 6;
            const int ocW = 110, ocH = 110;
            const int ow = ocW + (oFrame + oPadX) * 2;
            const int oh = ocH + oFrame * 2 + oPadTop + oPadBot;
            std::vector<DWORD> opx(static_cast<size_t>(ow) * static_cast<size_t>(oh), 0xFFFFFFFF);
            WinMimRenderAeroOverflowRimPixels(opx.data(), ow, oh, oPadX, oPadTop, oPadBot, oFrame, 96);
            bool oInteriorClean = true;
            for (int y = oPadTop + oFrame; y < oPadTop + oFrame + ocH; ++y)
            {
                for (int x = oPadX + oFrame; x < oPadX + oFrame + ocW; ++x)
                {
                    if (opx[static_cast<size_t>(y) * ow + x] != 0)
                    {
                        oInteriorClean = false;
                        break;
                    }
                }
                if (!oInteriorClean) break;
            }
            auto oAlpha = [&](int x, int y) -> BYTE { return static_cast<BYTE>((opx[static_cast<size_t>(y) * ow + x] >> 24) & 0xFF); };
            Check(oInteriorClean, "416 WinMimRenderAeroOverflowRimPixels keeps client interior strictly 0x00000000");
            Check(oAlpha(oPadX + ow / 2 - oPadX, oPadTop) == 232 && oAlpha(oPadX + ow / 2 - oPadX, oPadTop + 1) == 235
                && oAlpha(oPadX + ow / 2 - oPadX, oPadTop + 3) == 205,
                "416 Hidden tray single Aero rim: outer #495664 (232), bevel #E2F1FE (235), sky-blue ring (205)");
            Check(oAlpha(oPadX - 1, oh / 2) > oAlpha(0, oh / 2),
                "416 Hidden tray local shadow fades outward within 10px margin");
        }
    }

    std::printf("Geometry tests finished with %d failure(s).\n", g_failures);
    return g_failures;
}
