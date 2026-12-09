from pathlib import Path
import base64
import json
import os
import sqlite3
import subprocess
import uuid

root = Path.cwd()
scripts = root / 'build/out/payload'
ps = Path(os.environ["SystemRoot"])/"System32/WindowsPowerShell/v1.0/powershell.exe"
scratch = root/'build/out'/('SetupFixture-'+uuid.uuid4().hex[:8])
scratch.mkdir()
seed_rules = [{"Id":"base-one","Enabled":True,"OutboundTag":"direct","Domain":["domain:example.test"]}]
xray = {"hosts":{"internal.example":["203.0.113.8"],"other.test":["127.0.0.1"]}, "servers":["1.1.1.1"]}
sing = {"servers":[{"type":"udp","tag":"remote","server":"1.1.1.1","detour":"proxy"}],"rules":[],"final":"remote"}
gui_base = {"Inbound":[{"LocalPort":443,"Protocol":"socks"}],"TunModeItem":{"EnableTun":False,"StrictRoute":True},"SystemProxyItem":{"SystemProxyExceptions":"localhost;cdn.tsetmc.com"},"other":"original"}
claude_base = {"theme":"before","env":{"HTTP_PROXY":"http://127.0.0.1:37863","HTTPS_PROXY":"http://127.0.0.1:37863","NO_PROXY":"example.test","KEEP":"unchanged"}}

def shell(script, *args, expected=0):
    args=list(map(str,args))
    cmd="& '"+str(script).replace("'","''")+"' "
    while args:
        token=args.pop(0)
        if token in ('-LocalDnsServers', '-DirectDomainControllers', '-DirectLdapDiscoveryServers', '-DirectSmbServers'):
            items=[]
            while args and not args[0].startswith('-'):
                items.append("'"+args.pop(0).replace("'","''")+"'")
            cmd+=' '+token+' @('+','.join(items)+')'
        elif token.startswith('-'):
            cmd+=' '+token
        else:
            cmd+=" '"+token.replace("'","''")+"'"
    p = subprocess.run([str(ps),'-NoProfile','-ExecutionPolicy','Bypass','-Command',cmd],
                       capture_output=True,text=True,timeout=100)
    if p.returncode != expected:
        raise AssertionError(f"Unexpected exit {p.returncode}\n{p.stdout}\n{p.stderr}")
    return p.stdout

def create(name, missing_dns=False):
    base = scratch/name
    v2=base/'v2rayN/guiConfigs'; v2.mkdir(parents=True)
    startup=base/'startup'; startup.mkdir()
    claude=base/'.claude'; claude.mkdir()
    cf=claude/'settings.json'; cf.write_text(json.dumps(claude_base,indent=2),encoding='utf-8')
    vbs=startup/'Claude Proxy Watchdog.vbs'; vbs.write_text('ClaudeProtection previous startup\n',encoding='utf-8')
    gf=v2/'guiNConfig.json'; gf.write_text(json.dumps(gui_base,indent=2),encoding='utf-8')
    db=v2/'guiNDB.db'
    with sqlite3.connect(db) as conn:
        conn.executescript('CREATE TABLE RoutingItem(Id TEXT PRIMARY KEY, RuleSet TEXT, RuleNum INTEGER, IsActive INTEGER);'
                           'CREATE TABLE DNSItem(Id TEXT PRIMARY KEY, CoreType INTEGER, Enabled INTEGER, NormalDNS TEXT,'
                           ' UseSystemHosts INTEGER, DomainStrategy4Freedom TEXT,TunDNS TEXT);')
        conn.execute('INSERT INTO RoutingItem VALUES(?,?,?,?)',('prof',json.dumps(seed_rules),1,1))
        if not missing_dns:
            conn.execute('INSERT INTO DNSItem VALUES(?,?,?,?,?,?,?)',('xray',2,1,json.dumps(xray),1,'AsIs',None))
        conn.execute('INSERT INTO DNSItem VALUES(?,?,?,?,?,?,?)',('sing',24,1,json.dumps(sing),1,None,json.dumps(sing)))
    conn.close()
    defaults=[str(x) for x in ('-InstallRoot',base/'app','-StateRoot',base/'journal','-StartupDirectory',startup,
         '-ClaudeSettingsPath',cf,'-V2RayHome',v2.parent,'-TestMode','-NoPrompts','-SplitDns','-LocalZones','internal.example','-LocalDnsServers','192.0.2.53','198.51.100.53','-Tun')]
    return base,cf,vbs,gf,db,defaults

def baseline(db):
    with sqlite3.connect(db) as conn:
        return (conn.execute('SELECT * FROM RoutingItem').fetchall(),conn.execute('SELECT * FROM DNSItem ORDER BY Id').fetchall())

def install(defaults):
    return shell(scripts/'Setup.ps1',*defaults)

base,cf,vbs,gf,db,opts=create('exact')
raw=(cf.read_bytes(),vbs.read_bytes(),gf.read_bytes(),baseline(db))
print(install(opts + ['-DirectGitSshAddress', '192.0.2.10', '-DirectGitSshPort', '2222',
                      '-DirectDomainControllers', '192.0.2.11', '192.0.2.12',
                      '-DirectLdapDiscoveryServers', '192.0.2.12', '198.51.100.11',
                      '-DirectSmbServers', '198.51.100.12']))
changes=json.loads((base/'journal/installation.json').read_text(encoding='utf-8-sig'))['Changes']
assert {e['Kind'] for e in changes}=={'Startup','Database','GuiConfig','Claude','File'}
with sqlite3.connect(db) as c:
    rules=json.loads(c.execute('SELECT RuleSet FROM RoutingItem').fetchone()[0])
    assert len(rules)==11
    assert rules[0]['OutboundTag']=='proxy' and 'domain:claude.ai' in rules[0]['Domain']
    app_rule=rules[1]
    assert app_rule['OutboundTag']=='direct' and {'OUTLOOK.EXE','CiscoJabber.exe'}.issubset(app_rule['Process'])
    assert not any(key in app_rule for key in ('Network','Port','Ip','Domain','Protocol','InboundTag'))
    assert {'domain:ir','domain:internal.example','domain:tsetmc.com'}.issubset({d for r in rules if r['OutboundTag']=='direct' for d in r.get('Domain',[])})
    assert next(r for r in rules if r.get('Port')=='53')['Ip']==["192.0.2.53","198.51.100.53"]
    ssh_rule = {key: value for key, value in rules[-6].items() if key != 'Id'}
    assert ssh_rule == {'Enabled': True, 'Remarks': 'Claude Protector - Git SSH direct',
                        'OutboundTag': 'direct', 'Ip': ['192.0.2.10/32'], 'Port': '2222', 'Network': 'tcp'}
    controllers = ['192.0.2.11/32', '192.0.2.12/32']
    expected_domain_routes = [
        ('88', 'tcp,udp', controllers),
        ('389', 'tcp', controllers),
        ('389', 'udp', controllers + ['198.51.100.11/32']),
        ('445', 'tcp', controllers + ['198.51.100.12/32']),
    ]
    scoped_rules = rules[-5:-1]
    assert [(r['Port'], r['Network'], r['Ip']) for r in scoped_rules] == expected_domain_routes
    assert all(r['Enabled'] and r['OutboundTag'] == 'direct' and 'Process' not in r and 'Domain' not in r for r in scoped_rules)
    assert rules[-1]['OutboundTag']=='proxy'
    dx=json.loads(c.execute("SELECT NormalDNS FROM DNSItem WHERE Id='xray'").fetchone()[0])
    assert [s['address'] for s in dx['servers'][:2]]==["192.0.2.53","198.51.100.53"]
    assert dx['hosts']=={'other.test':['127.0.0.1']}
    ds=json.loads(c.execute("SELECT TunDNS FROM DNSItem WHERE Id='sing'").fetchone()[0])
    assert ds['servers'][0]['server']=="192.0.2.53" and ds['rules'][0]['server'].endswith("secondary")
assert json.loads(cf.read_text())['env']['HTTP_PROXY']=='http://127.0.0.1:443'
assert json.loads(cf.read_text())['env']['NO_PROXY']=='example.test,tsetmc.com'
assert json.loads(gf.read_text())['TunModeItem']=={'EnableTun':True,'StrictRoute':False}
assert json.loads(gf.read_text())['SystemProxyItem']['SystemProxyExceptions']=='localhost;cdn.tsetmc.com;www.tsetmc.com;old.tsetmc.com'
assert (base/'programs/Claude Protection.lnk').is_file()
assert (base/'app/Test-Claude-UDP443.cmd').is_file() and (base/'app/Register-Claude-QUIC-Rules.cmd').is_file()
installed=base/'app'
journal_file=base/'journal/installation.json'
pending=base/'journal/upgrade.json'
journal_before=journal_file.read_bytes()
log=installed/'Data/claude-termination.jsonl'
log.write_text('{"reason":"fixture"}\n',encoding='utf-8')
before_update=(cf.read_bytes(),vbs.read_bytes(),gf.read_bytes(),baseline(db),log.read_bytes())
old_binary=b'older installed program'
partial_binary=b'interrupted program replacement'
installed_app=installed/'ClaudeProtection.exe'
installed_app.write_bytes(partial_binary)
(installed/'JabberRoutes.ps1').unlink()
pending.write_text(json.dumps({
    'Root':str(installed), 'Token':json.loads(journal_before.decode('utf-8-sig'))['Token'],
    'PreviousVersion':'7.0.14', 'Files':[{'Name':'ClaudeProtection.exe',
        'Before':base64.b64encode(old_binary).decode(), 'After':base64.b64encode(partial_binary).decode()}]
}),encoding='utf-8')
assert 'Updated Claude Protection' in install(opts)
assert installed_app.read_bytes()==(scripts/'ClaudeProtection.exe').read_bytes()
assert (installed/'JabberRoutes.ps1').is_file() and not pending.exists()
assert 'Updated Claude Protection' in install(opts)
assert journal_file.read_bytes()==journal_before
assert (cf.read_bytes(),vbs.read_bytes(),gf.read_bytes(),baseline(db),log.read_bytes())==before_update
print('Interrupted upgrade recovered, then in-place reinstall preserved all settings and the original uninstall journal.')
print(shell(scripts/'Test-Claude-UDP443.ps1','-SelfTest'))
print(shell(scripts/'Setup.ps1','-Mode','Uninstall',*opts))
assert (cf.read_bytes(),vbs.read_bytes(),gf.read_bytes(),baseline(db))==raw
assert not (base/'app').exists() and not (base/'journal').exists()
assert not (base/'programs/Claude Protection.lnk').exists()
print('Exact install/uninstall restoration verified.')

base,cf,vbs,gf,db,opts=create('merge')
install(opts)
with sqlite3.connect(db) as c:
    optional_rules = json.loads(c.execute('SELECT RuleSet FROM RoutingItem').fetchone()[0])
    assert len(optional_rules) == 6 and not any(r.get('Remarks') == 'Claude Protector - Git SSH direct' for r in optional_rules)
obj=json.loads(cf.read_text()); obj['theme']='new preference'; obj['env']['OTHER']='new'; cf.write_text(json.dumps(obj))
obj=json.loads(gf.read_text()); obj['other']='changed'; gf.write_text(json.dumps(obj))
shell(scripts/'Setup.ps1','-Mode','Uninstall',*opts)
obj=json.loads(cf.read_text()); assert obj['theme']=='new preference' and obj['env']['OTHER']=='new'
assert obj['env']['HTTP_PROXY']=='http://127.0.0.1:37863'
obj=json.loads(gf.read_text()); assert obj['other']=='changed' and obj['TunModeItem']==gui_base['TunModeItem']
print('Unrelated later edits were preserved.')

base,cf,vbs,gf,db,opts=create('failed-transaction',True)
raw=(cf.read_bytes(),vbs.read_bytes(),gf.read_bytes(),baseline(db))
shell(scripts/'Setup.ps1',*opts,expected=1)
assert (cf.read_bytes(),vbs.read_bytes(),gf.read_bytes(),baseline(db))==raw
assert not (base/'app').exists() and not (base/'journal').exists()
print('Failed installation rolled back without touching the original configuration.')

base,cf,vbs,gf,db,opts=create('external-routing-edit')
install(opts)
with sqlite3.connect(db) as c:
    c.execute("UPDATE RoutingItem SET RuleNum=77")
contested=baseline(db)[0]
out=shell(scripts/'Setup.ps1','-Mode','Uninstall',*opts,expected=1)
assert baseline(db)[0]==contested
assert (base/'journal/installation.json').is_file()
assert json.loads(cf.read_text())==claude_base
print('A conflicting later routing edit was preserved and the rollback journal was retained.')
