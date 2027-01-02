import subprocess,re,time,sys,os,html
bad=0; os.makedirs('shots',exist_ok=True)
def adb(*a,binary=False):
    r=subprocess.run(['adb',*a],capture_output=True,timeout=60); return r.stdout if binary else r.stdout.decode(errors='replace')
def sh(c): return adb('shell',c)
def ui():
    for _ in range(4):
        sh('rm -f /sdcard/u.xml; uiautomator dump /sdcard/u.xml'); x=sh('cat /sdcard/u.xml')
        if '<hierarchy' in x: return x
        time.sleep(1)
    return ''
def nodes():
    for m in re.finditer(r'<node [^>]*>',ui()):
        n=dict(re.findall(r'([\w-]+)="([^"]*)"',m.group(0))); n['text']=html.unescape(n['text']); yield n
def find(t,cls=''): return next((n for n in nodes() if t.lower() in n['text'].lower() and cls in n['class']),None)
def wait(t,s=25,cls=''):
    e=time.time()+s
    while time.time()<e:
        n=find(t,cls)
        if n: return n
        time.sleep(.5)
def centre(n):
    a=list(map(int,re.findall(r'\d+',n['bounds']))); return (a[0]+a[2])//2,(a[1]+a[3])//2
def tap(t,cls='',hold=False,s=25):
    n=wait(t,s,cls)
    if not n: check('there is "%s" to tap'%t,False); return
    x,y=centre(n); sh(f'input swipe {x} {y} {x} {y} 900' if hold else f'input tap {x} {y}'); time.sleep(1.2)
def shot(f): open(f'shots/{f}.png','wb').write(adb('exec-out','screencap','-p',binary=True))
def host(): return open('host.log',encoding='utf-8').read()
def check(w,ok,got=''):
    global bad; bad+=not ok; print('ok  ' if ok else 'BAD ',w,got if not ok else '',flush=True)
    if not ok: shot('bad-%d'%bad); print([n['text'] for n in nodes() if n['text']][:30])
def told(t,s=15):
    e=time.time()+s
    while time.time()<e:
        if t in host(): return True
        time.sleep(.3)
    return False
P='io.github.islandx.phone'
sdk=int(sh('getprop ro.build.version.sdk')); print('Android sdk',sdk)
sh(f'pm grant {P} android.permission.POST_NOTIFICATIONS'); sh(f'appops set {P} SYSTEM_ALERT_WINDOW allow')
sh('settings put global window_animation_scale 0; settings put global transition_animation_scale 0')
sh(f'am start -n {P}/.MainActivity'); check('the app opens',bool(wait('Pair with your PC',40))); shot('1-pair')
n=next((n for n in nodes() if 'EditText' in n['class']),None)
if n: x,y=centre(n); sh(f'input tap {x} {y}'); time.sleep(1); sh('input text 10.0.2.2:47999'); time.sleep(1); sh('input keyevent 111'); time.sleep(1)
b=[n for n in nodes() if n['text'].lower()=='pair' and 'Button' in n['class']]
if b: x,y=centre(b[-1]); sh(f'input tap {x} {y}')
check('the code shows',bool(wait('Pair with Test PC?'))); shot('2-code')
b=[n for n in nodes() if n['text'].lower()=='pair' and 'Button' in n['class']]
if b: x,y=centre(b[-1]); sh(f'input tap {x} {y}')
check('linked',bool(wait('Linked with Test PC'))); check('the PC says so too',told('phone ')); time.sleep(3); shot('3-linked')
check('a file from the PC went',told('sent True',30)); check('it is on the phone','report.txt' in sh('find /sdcard/Download /sdcard/Android -name "report*" 2>/dev/null'))
sh('cmd statusbar expand-notifications'); time.sleep(2); shot('3a-notifications'); tap('From your PC'); time.sleep(4)
if find('HTML Viewer'): tap('HTML Viewer'); time.sleep(1)
for t in ('Just once','JUST ONCE'):
    if find(t): tap(t); time.sleep(3)
shot('3b-file-open'); check('the file opens from its notification',bool(wait('hello from the file',15)))
print(sh('cmd package query-activities --brief -a android.intent.action.VIEW -t text/plain')); print(chr(10).join([l for l in adb('logcat','-d').splitlines() if 'START u0' in l or 'ackground activity' in l][-6:]))
sh('cmd statusbar collapse'); sh(f'am start -n {P}/.MainActivity'); time.sleep(2)
import glob
r=subprocess.run(['adb','install','-r',glob.glob('artifacts/*.apk')[0]],capture_output=True,text=True,timeout=120); check('the new version installs over the old',r.returncode==0,r.stdout+r.stderr)
print(sh(f'dumpsys package {P} | grep versionName')); time.sleep(6); before=host().count('phone '); sh(f'am start -n {P}/.MainActivity')
check('linked after the update, without pairing again',bool(wait('Linked with Test PC',30)))
tap('Notes','Button'); check('the PC note is listed',bool(wait('from the PC'))); check('it says they are the same',bool(find('The same on Test PC'))); shot('4-notes')
tap('New note'); time.sleep(1); sh('input text milk'); sh('input keyevent 66'); sh('input text eggs'); time.sleep(.5); shot('5-editor-keyboard')
tap('Tick'); check('the new note reached the PC',told('milk|[ ] eggs')); tap('Pin','Button'); check('pinned there',told('pinned True')); shot('6-editor')
sh('settings put system accelerometer_rotation 0; settings put system user_rotation 1'); time.sleep(3); check('turned: the note stays open',bool(find('[ ] eggs'))); shot('7-turned')
sh('settings put system user_rotation 0'); time.sleep(3)
tap('Unpin','Button'); check('unpinned there too',told('changed milk|[ ] eggs pinned False')); tap('Pin','Button',s=5); tap('Done'); check('back in the list, with its progress',bool(wait('0/1 done'))); shot('8-list')
tap('from the PC',hold=True); tap('Delete','Button'); check('deleted on the PC',told('deleted pc'))
sh('input keyevent 4'); check('back to the first screen',bool(wait('Linked with Test PC')))
tap('Copied texts','Button'); check('the PC copy is listed',bool(wait('copied on the PC'))); shot('9-copies')
tap('copied on the PC',hold=True); shot('10-more'); tap('Pin'); check('pinned on the PC',told('*copied on the PC')); check('and here',bool(wait('Pinned')))
sh('input keyevent 4')
sh(f'am start -n {P}/.ShareActivity -a android.intent.action.SEND -t text/plain --es android.intent.extra.TEXT "copy from phone"'); check('shared text reached the PC',told('clip copy from phone'))
sh(f'am start -n {P}/.MainActivity'); time.sleep(1); tap('Copied texts','Button'); check('its copy is in the list',bool(wait('copy from phone')))
for _ in range(5): sh(f'am force-stop {P}'); time.sleep(1); sh(f'am start -n {P}/.MainActivity'); time.sleep(4)
check('linked again after each stop',bool(wait('Linked with')))
tap('Notes','Button'); check('notes stay after the app was closed',bool(wait('milk')))
# The PC goes: tries get rare while the screen is off, and come at once when it is on again.
import socket,threading
subprocess.run(['pkill','-f','host.dll']); time.sleep(1); tries=[]
l=socket.socket(); l.setsockopt(socket.SOL_SOCKET,socket.SO_REUSEADDR,1); l.bind(('127.0.0.1',47999)); l.listen(9)
def take():
    while True:
        c,_=l.accept(); tries.append(time.time()); c.close()
threading.Thread(target=take,daemon=True).start()
sh('input keyevent 223'); t0=time.time(); time.sleep(100); n=len(tries); print('tries, screen off:',[round(t-t0) for t in tries])
check('few tries while the screen is off',1<=n<=8,n); t1=time.time(); sh('input keyevent 224'); time.sleep(4)
check('tried at once with the screen on',any(t>t1 for t in tries))
sh('input keyevent 82'); time.sleep(1); sh(f'am start -n {P}/.MainActivity'); time.sleep(2); shot('10a-screen-on')
sh('cmd uimode night yes'); time.sleep(3); shot('11-dark')
sh('cmd uimode night no; input keyevent 4')
# Anything a finger can do, 4000 times, the same each run; then other languages' direction, big text, little room.
print(adb('shell',f'monkey -p {P} -s 7 --throttle 25 --pct-syskeys 0 --pct-appswitch 2 --ignore-security-exceptions 4000')[-300:]); check('random touches: no crash','FATAL' not in adb('logcat','-b','crash','-d'))
sh('settings put system font_scale 1.3; wm density 560'); sh(f'am force-stop {P}; am start -n {P}/.MainActivity'); time.sleep(4); shot('12-big-text')
sh('settings put system font_scale 1.0; wm density reset; settings put global always_finish_activities 1'); sh(f'am start -n {P}/.PageActivity'); time.sleep(1); sh(f'am force-stop {P}; am start -n {P}/.MainActivity'); time.sleep(3); shot('13-after')
check('it still opens',any(P in n.get('package','') for n in nodes()))
c=adb('logcat','-b','crash','-d'); check('no crash',P not in c,c[-1500:])
print(bad,'bad'); sys.exit(bad>0)
