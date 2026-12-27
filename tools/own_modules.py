"""Register original WinMim modules without modifying the pinned upstream collection."""
from prepare import ROOT,sha

def register(catalog):
    source=ROOT/'src/WinMim.Native/winmim-shell-behavior.wh.cpp'
    module={'id':'winmim-shell-behavior','name':'WinMim: классические переходы оболочки',
      'description':'Свойства панели задач и классические переходы из Параметров в штатную Панель управления.',
      'category':'Поведение','author':'WinMim contributors','version':'0.13.8','license':'GPL-3.0',
      'sourceUrl':'src/WinMim.Native/winmim-shell-behavior.wh.cpp',
      'sourcePath':'src/WinMim.Native/winmim-shell-behavior.wh.cpp','sourceSha256':sha(source),
      'includes':['explorer.exe','StartMenu.exe','control.exe','WinMim.ShellProbe.exe'],'excludes':[], 'architecture':['x86-64'],
      'defaultSettings':{'controller':'','useOwnTaskbarDialog':'1','useXpControlPanel':'0','enableXpStartFooter':'0','uiLanguage':''},'criticalProcess':False,'requiresResources':False,
      'conflicts':[],'status':'source','binaries':[], 'compilerOptions':'-lshell32 -lole32 -lgdi32 -lmsimg32 -lcomctl32 -lshlwapi'}
    previous=next((m for m in catalog['modules'] if m['id']==module['id']),None)
    if previous and previous['sourceSha256']==module['sourceSha256']:
        module['status']=previous['status'];module['binaries']=previous['binaries']
    catalog['modules']=[m for m in catalog['modules'] if m['id']!=module['id']]+[module]
    for profile in catalog['profiles']:
        if profile['id']=='seven' and module['id'] not in profile['modules']:
            profile['modules'].append(module['id'])
        if profile['id']=='seven':
            available={m['id'] for m in catalog['modules']}
            extras=['winmim-seven-taskbar','settings-to-control-panel','classic-taskbar-properties','win7-network-flyout-recreation',
                'win7-open-with-dialog','win7-legacy-applet-restorer','win7-action-center-recreation','win7-display-control-panel-restorer','uifile-override']
            profile['modules']=[m for m in profile['modules'] if m!='control-panel-revival']
            for extra in extras:
                if extra in available and extra not in profile['modules']:profile['modules'].append(extra)
            defaults={
                'aerexplorer':{'noribbon':'1','hidetitle':'1','detailspane':'1','navbarglass':'1','aerotravel':'1','tbst':'seven','npst':'seven','oldsearch':'1','smalladdress':'1','nopins':'1','nopcfolders':'1','classicgrouping':'1','alwayscpl':'1'},
                'aero-tray':{'composition':'aero'},
                'settings-to-control-panel':{'RedirectSystemTray':'1','RedirectDisplayPages':'1','FallbackMode':'2'},
                'win7-legacy-applet-restorer':{'inlinePersonalizationNavigation':'1'},
                'win7-action-center-recreation':{'enableNotificationSimulation':'0','enableHotkey':'0','theme':'light'},
                'win7-network-flyout-recreation':{'enableHotkey':'0','theme':'light'},
                'win7-open-with-dialog':{'defaultAssociationBehavior':'disabled','darkMode':'light'}}
            for name,settings in defaults.items():
                if name in available:
                    target=profile.setdefault('settings',{}).setdefault(name,{})
                    for key,value in settings.items():target[key]=value

    seven_tb_source=ROOT/'src/WinMim.Native/winmim-seven-taskbar.wh.cpp'
    seven_tb={'id':'winmim-seven-taskbar','name':'WinMim: кнопки панели задач Windows 7 Aero','description':'Рисует глянцевые кнопки панели задач Windows 7 Aero, масштабирует крупные значки до 32px в слотах 60px, возвращает кнопку «Свернуть все окна» 15px при первом применении, исправляет оверлей закрытия миниатюр и добавляет рамку Aero Glass и ссылку «Настроить...» для окна скрытых значков трея.',
      'category':'Оформление','author':'WinMim contributors','version':'0.8.14','license':'GPL-3.0',
      'sourceUrl':'src/WinMim.Native/winmim-seven-taskbar.wh.cpp','sourcePath':'src/WinMim.Native/winmim-seven-taskbar.wh.cpp','sourceSha256':sha(seven_tb_source),
      'includes':['explorer.exe'],'excludes':[],'architecture':['x86-64'],'defaultSettings':{'uiLanguage':''},'criticalProcess':False,'requiresResources':False,
      'conflicts':[],'status':'source','binaries':[],'compilerOptions':'-luxtheme -ldwmapi -lcomctl32 -lgdi32 -luser32 -lshell32 -lole32 -ladvapi32'}
    previous_seven_tb=next((m for m in catalog['modules'] if m['id']==seven_tb['id']),None)
    if previous_seven_tb and previous_seven_tb['sourceSha256']==seven_tb['sourceSha256']:
        seven_tb.update(status=previous_seven_tb['status'],binaries=previous_seven_tb['binaries'])
    catalog['modules']=[m for m in catalog['modules'] if m['id']!=seven_tb['id']]+[seven_tb]
    for profile in catalog['profiles']:
        if profile['id']=='seven' and seven_tb['id'] not in profile['modules']:
            profile['modules'].append(seven_tb['id'])

    frame_source=ROOT/'src/WinMim.Native/winmim-classic-frames.wh.cpp'
    frame={'id':'winmim-classic-frames','name':'WinMim: классические рамки окон','description':'Штатные классические или тематизированные basic-рамки для Windows 10 x64.','category':'Оформление','author':'WinMim contributors','version':'0.5.0','license':'GPL-3.0','sourceUrl':'src/WinMim.Native/winmim-classic-frames.wh.cpp','sourcePath':'src/WinMim.Native/winmim-classic-frames.wh.cpp','sourceSha256':sha(frame_source),'includes':['*'],'excludes':['dwm.exe','winlogon.exe','consent.exe','LogonUI.exe'],'architecture':['x86','x86-64'],'defaultSettings':{'basicThemed':'0'},'criticalProcess':False,'requiresResources':False,'conflicts':[],'status':'source','binaries':[],'compilerOptions':'-ldwmapi -luxtheme -ladvapi32'}
    previous_frame=next((m for m in catalog['modules'] if m['id']==frame['id']),None)
    if previous_frame and previous_frame['sourceSha256']==frame['sourceSha256']:frame.update(status=previous_frame['status'],binaries=previous_frame['binaries'])
    catalog['modules']=[m for m in catalog['modules'] if m['id']!=frame['id']]+[frame]

    winver_source=ROOT/'src/WinMim.Native/winmim-classic-winver.wh.cpp'
    winver={'id':'winmim-classic-winver','name':'WinMim: классический winver','description':'Добавляет строку доступной физической памяти в окно «О программе Windows» (winver.exe) как в Windows XP.','category':'Поведение','author':'WinMim contributors','version':'0.1.0','license':'GPL-3.0','sourceUrl':'src/WinMim.Native/winmim-classic-winver.wh.cpp','sourcePath':'src/WinMim.Native/winmim-classic-winver.wh.cpp','sourceSha256':sha(winver_source),'includes':['winver.exe'],'excludes':[],'architecture':['x86-64'],'defaultSettings':{},'criticalProcess':False,'requiresResources':False,'conflicts':[],'status':'source','binaries':[],'compilerOptions':'-lgdi32'}
    previous_winver=next((m for m in catalog['modules'] if m['id']==winver['id']),None)
    if previous_winver and previous_winver['sourceSha256']==winver['sourceSha256']:winver.update(status=previous_winver['status'],binaries=previous_winver['binaries'])
    catalog['modules']=[m for m in catalog['modules'] if m['id']!=winver['id']]+[winver]
    classic95=['winmim-shell-behavior','winmim-classic-frames','classic-taskbar-buttons-lite','aerexplorer','classic-theme-explorer-lite','classic-theme-transparency-fix','syslistview32-enabler','remove-command-bar','disable-navigation-bar','classic-uwp-fix','eradicate-immersive-menus','legacy-file-copy','old-this-pc-commands','msg-box-font-fix']
    if any(m['id']=='taskbar-thumbnails' for m in catalog['modules']):classic95.append('taskbar-thumbnails')
    if all(any(m['id']==id for m in catalog['modules']) for id in classic95):
        catalog['profiles']=[p for p in catalog['profiles'] if p['id']!='windows95']+[{'id':'windows95','name':'Windows 95 (стенд)','accent':'#008080','description':'Классическая отрисовка, системные метрики и исправления Explorer. Требуется отдельно включённый ClassicSession.','modules':classic95,'settings':{'aerexplorer':{'noribbon':'1','hidetitle':'0','detailspane':'0'},'classic-theme-transparency-fix':{'removeDialogTransparency':'1'}}}]
        catalog['profiles'][-1]['settings']['taskbar-thumbnails']={'mode':'listOnClick','noTooltips':'0'}

    # Keep the native navigation bands and exclude the competing Classic95
    # Explorer and taskbar customizations. Combine proven XP-compatible mods for
    # authentic Explorer, Control Panel, tray clock, dialogs and Start behavior.
    xp=[
        'winmim-shell-behavior',
        'winmim-classic-frames',
        'winmim-classic-winver',
        'fix-basic-caption-text',
        'aerexplorer',
        'classic-explorer-treeview',
        'classic-desktop-icons',
        'classic-file-picker-dialog',
        'syslistview32-enabler',
        'eradicate-immersive-menus',
        'legacy-file-copy',
        'old-this-pc-commands',
        'msg-box-font-fix',
        'settings-to-control-panel',
        'win7-legacy-applet-restorer',
        'win7-open-with-dialog',
        'win32-tray-clock-experience',
        'disable-office-hotkeys',
    ]
    catalog['profiles']=[p for p in catalog['profiles'] if p['id']!='windowsxp']+[{
        'id':'windowsxp','name':'Windows XP','accent':'#0054E3',
        'description':'Полное преобразование рабочего стола Windows 10 в Windows XP: рамки, Проводник, панель задач, меню «Пуск», диалоги, значки рабочего стола и Панель управления.',
        'modules':xp,'settings':{
            'winmim-classic-frames':{'basicThemed':'1'},
            'msg-box-font-fix':{'style':'xp'},
            'classic-desktop-icons':{
                'oldselection':'1','background':'0','noselect':'0',
                'margin_top':'0','limit_to_working_space':'1'
            },
            'aerexplorer':{
                'noribbon':'1','hidetitle':'0','detailspane':'0',
                'navbarglass':'0','nocomposition':'1','aerotravel':'0','noup':'0',
                'npst':'default','oldsearch':'1','smalladdress':'1',
                'nopins':'1','nopcfolders':'1','classicgrouping':'1'
            },
            'classic-explorer-treeview':{
                'DrawLines':'0','HotTracking':'1','LinesAtRoot':'0',
                'GradientBackground':'1','DrawButtons':'0'
            },
            'settings-to-control-panel':{
                'RedirectSystemTray':'1','RedirectDisplayPages':'1','FallbackMode':'2'
            },
            'win7-open-with-dialog':{'defaultAssociationBehavior':'disabled'}
        }}]
