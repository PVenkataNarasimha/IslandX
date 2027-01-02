import subprocess,re,time,sys,os,html
bad=0; os.makedirs('shots',exist_ok=True)
def adb(*a,binary=False):
    r=subprocess.run(['adb',*a],capture_output=True,timeout=400); return r.stdout if binary else r.stdout.decode(errors='replace')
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

sh('logcat -b crash -c')
def crash(): return adb('logcat','-b','crash','-d')
def pid(): return sh(f'pidof {P}').strip()
def after(what,wait_s=6):
    time.sleep(wait_s); c=crash(); ok=P not in c
    print('ok  ' if ok else 'BAD ',what,'' if ok else '\n'.join(l for l in c.splitlines() if 'Exception' in l or 'islandx' in l)[:900],flush=True)
    global bad; bad+=not ok
    sh('logcat -b crash -c')
    if not ok: sh(f'am start -n {P}/.MainActivity'); time.sleep(8)

def alive(what):
    p=pid(); print('pid',p or 'NONE','|',what,'| service',('LinkService' in sh(f'dumpsys activity services {P}')),flush=True); return p
def why(): print('\n'.join(l[:260] for l in sh('logcat -d -b system,main,events').splitlines() if P in l and re.search('Kill|kill|died|am_proc|Force|Scheduling restart|Bad|bad|NotAllowed|am_crash|stop',l))[-2500:]); sh('logcat -b system,main,events -c')
adb('root'); time.sleep(4); adb('wait-for-device'); sh('logcat -b system,main,events -c')
alive('linked'); sh('input keyevent 3'); time.sleep(75); a=alive('75 s after Home'); why()
S=f'am start -n {P}/.ShareActivity -a android.intent.action.SEND -t image/png --eu android.intent.extra.STREAM '
for u in ['content://nobody.is.here/1','content://settings/system','file:///sdcard/none.png','x']: sh(S+u); time.sleep(6); alive('shared '+u)
why(); sh(f'am start -n {P}/.ShareActivity -a android.intent.action.SEND_MULTIPLE -t image/png'); time.sleep(6); alive('shared nothing, several'); sh('input keyevent 3'); time.sleep(30); alive('30 s later'); why()
sh(f'am start -n {P}/.MainActivity'); time.sleep(8); sh('input keyevent 3'); time.sleep(20)
for n in range(2):
    old=alive('before the kill'); sh(f'kill -9 {old}') if old else None
    for i in range(9):
        time.sleep(10); p=pid()
        if p and p!=old: break
    alive(f'{(i+1)*10} s after the kill'); why()
after('killed twice')
sh(f'am start -n {P}/.MainActivity'); print('ok  ' if wait('Linked with',60) else 'BAD ','linked again when opened')
done=0
for seed in range(1,13):
    o=sh(f'monkey -p {P} -s {seed} --throttle 15 --pct-syskeys 0 --pct-appswitch 2 --ignore-security-exceptions 500'); m=re.search(r'Events injected: (\d+)',o); done+=int(m.group(1)) if m else 0
print('random touches',done); after('random touches')
print(bad,'bad'); sys.exit(0)
