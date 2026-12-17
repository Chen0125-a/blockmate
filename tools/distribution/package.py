"""Build the offline Windows EXE installer and portable ZIP from a verified host export."""
import argparse
import hashlib
import json
import os
import shutil
import subprocess
import tempfile
import uuid
import xml.etree.ElementTree as ET
import zipfile
from pathlib import Path
from dataclasses import dataclass

from PIL import Image, ImageDraw
from verify_artifacts import check as check_artifacts

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
VERSION = '0.7.0'
ARTIFACT = 'Blockmate-' + VERSION + '-alpha'
RUNTIME = 'data_DesktopProbe_windows_x86_64'
DEFAULT_HASH = '95762038bf829a4f3fc6c05485e616e771ea0e8432b819c319ed8c7edae43ee4'
NS = 'http://schemas.microsoft.com/wix/2006/wi'

@dataclass(frozen=True)
class Product:
    key: str = 'blockmate'
    folder: str = 'Blockmate'
    title: str = 'Blockmate'
    run_name: str = 'DesktopStevePet'
    upgrade: str = '441391D8-8850-4710-9BC2-475E8A70C551'
    version: str = VERSION

    @property
    def code(self):
        return str(uuid.uuid5(uuid.NAMESPACE_URL, 'urn:'+self.key+':product:'+self.version)).upper()

    def write_ids(self, path):
        values = {'Folder':self.folder, 'Title':self.title, 'Version':self.version, 'RunName':self.run_name,
                  'UpgradeCode':'{'+self.upgrade+'}', 'ProductCode':'{'+self.code+'}',
                  'LegacyCode':'{'+str(uuid.uuid5(uuid.NAMESPACE_URL,'urn:'+self.key+':product:0.1.0')).upper()+'}'}
        members = '\n'.join('    public const string '+key+' = '+json.dumps(value, ensure_ascii=False)+';' for key,value in values.items())
        path.write_text('[assembly: System.Reflection.AssemblyVersion("'+self.version+'.0")]\ninternal static class ProductIds {\n'+members+'\n}\n',encoding='utf-8-sig')


def digest(path):
    sha = hashlib.sha256()
    with path.open('rb') as stream:
        for block in iter(lambda: stream.read(1024 * 1024), b''):
            sha.update(block)
    return sha.hexdigest()


def copied(source, target):
    target.parent.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(source, target)
    if digest(target) != digest(source):
        raise ValueError('Copy mismatch: ' + str(source))


def compile_app(sources, out, icon, resources=(), manifest=None):
    compiler = Path(os.environ['WINDIR']) / 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
    subprocess.run([compiler, '/nologo', '/target:winexe', '/platform:x64', '/optimize+', '/codepage:65001',
                    '/win32icon:' + str(icon), '/out:' + str(out), '/r:System.Windows.Forms.dll', '/r:System.Drawing.dll'] +
                   ['/resource:'+str(path)+','+name for path,name in resources] +
                   (['/win32manifest:'+str(manifest)] if manifest else []) + list(sources),check=True)


def stage_payload(host, stage, scratch, default, product):
    manifest = json.loads((host / 'skin-host.json').read_text(encoding='utf-8-sig'))
    if not manifest['physicalLoop'] or digest(default) != DEFAULT_HASH:
        raise ValueError('Expected a physical host and the approved redistributable skin.')
    for key, name in [('exeSha256', 'DesktopProbe.exe'), ('pckSha256', 'DesktopProbe.pck'),
                      ('overrideSha256', 'override.cfg'), ('candidateDllSha256', RUNTIME + '/DesktopProbe.dll')]:
        if digest(host / name) != manifest[key].lower():
            raise ValueError('Unverified host input ' + name)
        copied(host / name, stage / name)
    for source in (host / RUNTIME).rglob('*'):
        if source.is_file():
            if source.suffix.lower() not in {'.dll', '.exe', '.json', '.dat', '.bin'}:
                raise ValueError('Unexpected runtime file: ' + str(source))
            copied(source, stage / source.relative_to(host))
    runtime_config = json.loads((stage/RUNTIME/'DesktopProbe.runtimeconfig.json').read_text(encoding='utf-8-sig'))
    fw = next(x for x in runtime_config['runtimeOptions']['includedFrameworks'] if x['name'] == 'Microsoft.NETCore.App')
    for name in ['coreclr.dll', 'hostfxr.dll', 'hostpolicy.dll', 'System.Private.CoreLib.dll', 'GodotSharp.dll']:
        if not (stage/RUNTIME/name).is_file():
            raise ValueError('Missing self-contained runtime component ' + name)
    copied(default, stage/'assets/default.png')
    copied(HERE/'installer-art'/'Blockmate.ico',scratch/'Blockmate.ico')
    copied(HERE/'installer-art'/'blockmate.png',scratch/'Blockmate.png')
    copied(HERE/'installer-art'/'Studio.ico',stage/'assets/studio.ico')
    for ext in ('ico','png'):
        copied(scratch/('Blockmate.'+ext),stage/('assets/blockmate.'+ext))
    product.write_ids(scratch/'ProductIds.cs')
    compile_app([HERE/'Blockmate.cs',HERE/'StartupPreference.cs',scratch/'ProductIds.cs'], stage/'Blockmate.exe',scratch/'Blockmate.ico')
    subprocess.run(['powershell.exe', '-NoProfile', '-File', ROOT/'tools/SkinStudio/Build-Launcher.ps1', '-OutputDirectory', stage], check=True)
    if b'HttpListener' in (stage/'SkinStudio.exe').read_bytes() or (stage/'SkinStudio').exists():
        raise ValueError('Web studio detected. Build the native workbench before packaging.')
    (stage/'快速上手.txt').write_text((HERE/'quick-start.txt').read_text(encoding='utf-8'), encoding='utf-8-sig')
    notices = stage/'licenses'
    copied(ROOT/'LICENSE', notices/'Blockmate-MIT.txt')
    pack = ROOT/'work/packages/microsoft.netcore.app.runtime.win-x64'/fw['version']
    for name in ['LICENSE.TXT', 'THIRD-PARTY-NOTICES.TXT']:
        copied(pack/name, notices/('DOTNET-'+name))
    env = os.environ.copy()
    env.update(DOTNET_ROOT=str(ROOT/'work/toolchain/dotnet'), DOTNET_ROOT_X64=str(ROOT/'work/toolchain/dotnet'), DOTNET_ROLL_FORWARD='Major')
    proj = scratch/'engine'; proj.mkdir(); (proj/'project.godot').write_text('config_version=5\n', encoding='ascii')
    engine = next((ROOT/'work/toolchain/godot').rglob('*console.exe'))
    subprocess.run([engine, '--headless', '--path', proj, '--script', HERE/'engine_notices.gd', '--', notices/'GODOT-LICENSES.txt'], env=env, timeout=30, check=True)
    terms = (notices/'GODOT-LICENSES.txt').read_text(encoding='utf-8')
    if 'Jolt' not in terms or 'Permission is hereby granted' not in terms:
        raise ValueError('Engine notices missing expected components.')
    # Check content, even for binary PCK and assemblies, before either artifact is created.
    private_docs = Path.home()/'Documents'/'ChatGPT'
    forbidden = [str(ROOT), ROOT.as_posix(), str(private_docs), private_docs.as_posix(), 'mojang-steve-template.png']
    patterns = [s.encode(enc) for s in forbidden for enc in ('utf-8','utf-16-le')]
    for f in stage.rglob('*'):
        if f.is_file():
            data = f.read_bytes()
            if any(pattern in data for pattern in patterns):
                raise ValueError('Development path/template leaked in ' + str(f.relative_to(stage)))


def add(node, kind, **attrs):
    return ET.SubElement(node, kind, attrs)


def stable(prefix, text):
    return prefix + uuid.uuid5(uuid.NAMESPACE_URL, 'urn:blockmate:' + text).hex


def wix_source(stage, path, identity=Product()):
    root = ET.Element('Wix', xmlns=NS)
    product = add(root,'Product', Id=identity.code, Name=identity.title, Manufacturer='Blockmate', Version=identity.version, Language='2052', Codepage='936', UpgradeCode=identity.upgrade)
    add(product,'Package', InstallerVersion='500', InstallScope='perUser', Platform='x64', Compressed='yes', SummaryCodepage='936', Description='Blockmate · Windows x64')
    add(product,'MajorUpgrade', Schedule='afterInstallInitialize', DowngradeErrorMessage='已安装更新版本。')
    add(product,'MediaTemplate', EmbedCab='yes', CompressionLevel='medium')
    add(product,'Condition', Message='需要 64 位 Windows 环境；本版本面向 Windows 11。').text = 'Installed OR (VersionNT64 >= 603)'
    for name,value in [('ARPPRODUCTICON','ProductIcon'),('WIXUI_INSTALLDIR','INSTALLFOLDER'),('WIXUI_EXITDIALOGOPTIONALCHECKBOXTEXT','启动Blockmate'),('WIXUI_EXITDIALOGOPTIONALCHECKBOX','1')]:
        add(product,'Property',Id=name,Value=value)
    add(product,'Property',Id='ARPNOREPAIR',Value='1')
    add(product,'SetProperty',Id='ARPINSTALLLOCATION',Value='[INSTALLFOLDER]',After='CostFinalize',Sequence='execute')
    state_key='Software\\'+identity.folder+'\\Installer'
    saved=add(product,'Property',Id='BLOCKMATE_PREVIOUS_DIR')
    add(saved,'RegistrySearch',Id='FindPreviousDirectory',Root='HKCU',Key=state_key,Name='InstallDirectory',Type='raw',Win64='yes')
    add(product,'SetProperty',Id='INSTALLFOLDER',Value='[BLOCKMATE_PREVIOUS_DIR]',After='AppSearch',Sequence='both').text='Installed AND BLOCKMATE_PREVIOUS_DIR AND NOT INSTALLFOLDER'
    add(product,'Icon',Id='ProductIcon',SourceFile=str(path.parent/'Blockmate.ico'))
    for variable,bitmap in [('WixUIDialogBmp','dialog.bmp'),('WixUIBannerBmp','banner.bmp')]:
        add(product,'WixVariable',Id=variable,Value=str(HERE/'installer-art'/bitmap))
    add(product,'Icon',Id='StudioIcon',SourceFile=str(stage/'assets/studio.ico'))
    target = add(product,'Directory',Id='TARGETDIR',Name='SourceDir')
    programs = add(add(target,'Directory',Id='LocalAppDataFolder'),'Directory',Id='LocalPrograms',Name='Programs')
    install = add(programs,'Directory',Id='INSTALLFOLDER',Name=identity.folder)
    menu = add(add(target,'Directory',Id='ProgramMenuFolder'),'Directory',Id='BlockmateMenu',Name=identity.title)
    feature = add(product,'Feature',Id='Pet',Title='Blockmate',Level='1',Absent='disallow')
    def component(directory, label):
        cid = stable('C',label)
        c = add(directory,'Component',Id=cid,Guid=str(uuid.uuid5(uuid.NAMESPACE_URL, 'urn:'+identity.key+':component:'+label)),Win64='yes')
        add(c,'RegistryValue', Root='HKCU', Key='Software\\'+identity.folder+'\\Installer', Name=cid, Type='integer', Value='1',KeyPath='yes')
        add(feature,'ComponentRef',Id=cid)
        return c
    entries = {'.': install}
    for parent in [stage] + sorted(d for d in stage.rglob('*') if d.is_dir()):
        relative = parent.relative_to(stage).as_posix()
        if parent != stage:
            entries[relative] = add(entries[parent.parent.relative_to(stage).as_posix()],'Directory',Id=stable('D',relative),Name=parent.name)
        node = component(entries[relative], relative)
        if parent==stage:
            add(node,'RegistryValue',Root='HKCU',Key=state_key,Name='InstallDirectory',Type='string',Value='[INSTALLFOLDER]')
        add(node,'RemoveFolder',Id=stable('R',relative),On='uninstall')
        for file in sorted(f for f in parent.iterdir() if f.is_file()):
            name = file.relative_to(stage).as_posix()
            add(node,'File',Id=stable('F',name),Name=file.name,Source=str(file),Checksum='yes')
    links = component(menu,'start-menu')
    for title,args in [(identity.title,''),(identity.title+' · 设置','--settings'),(identity.title+' · 皮肤工作室','--studio')]:
        shortcut=add(links,'Shortcut',Id=stable('S',title),Name=title,Target='[INSTALLFOLDER]Blockmate.exe',WorkingDirectory='INSTALLFOLDER',Icon='StudioIcon' if args=='--studio' else 'ProductIcon')
        if args: shortcut.set('Arguments',args)
    desk = component(add(target,'Directory',Id='DesktopFolder'),'desktop-link')
    desk.set('Transitive','yes')
    add(desk,'Condition').text = 'BLOCKMATEDESKTOP="1"'
    add(desk,'Shortcut',Id='DesktopPetLink',Name=identity.title,Target='[INSTALLFOLDER]Blockmate.exe',WorkingDirectory='INSTALLFOLDER',Icon='ProductIcon',Description='启动桌面伙伴')
    add(links,'RemoveFolder',Id='RemoveMenu',On='uninstall')
    add(links,'RemoveFolder',Id='RemoveEmptyPrograms',Directory='LocalPrograms',On='uninstall')
    for action,args,ret in [('PrepareRemove','--prepare-uninstall','check'),('PrepareUpgrade','--prepare-upgrade','check'),('LaunchPet','','asyncNoWait')]:
        add(product,'CustomAction',Id=action,FileKey=stable('F','Blockmate.exe'),ExeCommand=args,Execute='immediate',Impersonate='yes',Return=ret)
    execute = add(product,'InstallExecuteSequence')
    add(execute,'Custom',Action='PrepareRemove',Before='InstallValidate').text='Installed AND REMOVE~="ALL" AND NOT UPGRADINGPRODUCTCODE'
    add(execute,'Custom',Action='PrepareUpgrade',Before='InstallValidate').text='Installed AND REMOVE~="ALL" AND UPGRADINGPRODUCTCODE'
    ui = add(product,'UI'); add(ui,'UIRef',Id='WixUI_InstallDir')
    for dlg,control,target,condition in [('WelcomeDlg','Next','InstallDirDlg','NOT Installed'),('InstallDirDlg','Back','WelcomeDlg','1')]:
        add(ui,'Publish',Dialog=dlg,Control=control,Event='NewDialog',Value=target,Order='9').text=condition
    add(ui,'Publish',Dialog='ExitDialog',Control='Finish',Event='DoAction',Value='LaunchPet',Order='1').text='WIXUI_EXITDIALOGOPTIONALCHECKBOX = 1 AND NOT Installed'
    ET.ElementTree(root).write(path,encoding='utf-8',xml_declaration=True)


def link_msi(stage, scratch, wix, product):
    source = scratch/'Product.wxs'; wix_source(stage,source,product)
    obj = scratch/'Product.wixobj'; msi = scratch/'Blockmate.msi'
    subprocess.run([wix/'candle.exe','-nologo','-out',obj,source],check=True)
    subprocess.run([wix/'light.exe','-nologo','-cultures:zh-cn','-ext','WixUIExtension','-spdb','-out',msi,obj],check=True)
    return msi


def wrap_msi(msi, scratch, setup):
    pin=scratch/'InstallerPayload.cs'
    pin.write_text('internal static class InstallerPayload { public const string Sha256 = "'+digest(msi)+'"; }',encoding='ascii')
    compile_app([HERE/'Setup.cs',HERE/'SetupWindow.cs',HERE/'LegacyMigration.cs',HERE/'StartupPreference.cs',HERE/'ProfileBackup.cs',scratch/'ProductIds.cs',pin],
                setup,scratch/'Blockmate.ico',[(msi,'Blockmate.msi'),(HERE/'installer-art/showcase.png','showcase.png')],HERE/'setup.manifest')


def write_portable(stage, archive):
    files = {f'Blockmate/{path.relative_to(stage).as_posix()}': path
             for path in sorted(stage.rglob('*')) if path.is_file()}
    with zipfile.ZipFile(archive, 'w', compression=zipfile.ZIP_DEFLATED, compresslevel=6) as z:
        for name, path in files.items():
            z.write(path, name)
    # A portable preview must stand on its own, even on hosts without MSI ICE.
    with zipfile.ZipFile(archive) as z:
        if z.namelist() != list(files):
            raise ValueError('Portable file list mismatch')
        for name, path in files.items():
            if hashlib.sha256(z.read(name)).hexdigest() != digest(path):
                raise ValueError('Portable file mismatch: ' + name)
    print('Verified portable files:', len(files))


def build(host, default, wix, out_dir, portable_only=False):
    out_dir.mkdir(parents=True,exist_ok=True)
    working = ROOT/'work/distribution-build'; working.mkdir(parents=True,exist_ok=True)
    with tempfile.TemporaryDirectory(prefix='stage-',dir=working) as d:
        scratch = Path(d); stage = scratch/'payload'; stage.mkdir()
        product=Product()
        stage_payload(host,stage,scratch,default,product)
        copied(wix/'LICENSE.TXT',stage/'licenses/WIX-INSTALLER-LICENSE.txt')
        archive = scratch/(ARTIFACT+'-portable-x64.zip')
        write_portable(stage, archive)
        artifacts = [archive]
        if not portable_only:
            msi=link_msi(stage,scratch,wix,product)
            setup=scratch/(ARTIFACT+'-Setup-x64.exe')
            wrap_msi(msi,scratch,setup)
            check_artifacts(setup, archive, wix)
            artifacts.insert(0, setup)
        sums = []
        for file in artifacts:
            sums.append(digest(file)+'  '+file.name)
            os.replace(file,out_dir/file.name)
        (out_dir/'SHA256SUMS.txt').write_text('\n'.join(sums)+'\n',encoding='ascii')
        print('\n'.join(sums))


if __name__ == '__main__':
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--host', type=Path, required=True)
    p.add_argument('--default-skin',type=Path,default=ROOT/'assets/default.png')
    p.add_argument('--wix',type=Path,required=True,help='Official WiX 3.14.1 tools directory')
    p.add_argument('--portable-only',action='store_true',help='Build and verify a local ZIP preview without producing an installer')
    p.add_argument('--out',type=Path)
    a=p.parse_args()
    suffix = '-portable-preview' if a.portable_only else '-win-x64'
    out = a.out or ROOT/'build'/(ARTIFACT+suffix)
    if a.portable_only and any(out.glob('*-Setup-*.exe')):
        p.error('Use a separate preview directory to preserve release checksums')
    build(a.host.resolve(),a.default_skin.resolve(),a.wix.resolve(),out.resolve(),a.portable_only)
