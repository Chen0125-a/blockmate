"""Build Blockmate on Windows x64 from this checkout using verified upstream archives."""
import argparse
import hashlib
import json
import os
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile
import zipfile


ROOT = Path(__file__).resolve().parent
WORK = ROOT / 'work'
TOOLS = WORK / 'toolchain'
RELEASES = 'https://github.com/godotengine/godot-builds/releases/download/4.7.2-stable/Godot_v4.7.2-stable_mono_'
ARCHIVES = {
    'godot.zip': (RELEASES+'win64.zip', 'sha256', 'a2a48473a7414c5f19fab690518caebb738c09ef9601f6bd2388676a7f53b3c0'),
    'templates.tpz': (RELEASES+'export_templates.tpz', 'sha256', '92f8681e349ef1f90891b792da95e3b2b0bd1ed610b78018c58feb2d87e15a9d'),
    'dotnet.zip': ('https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.401/dotnet-sdk-10.0.401-win-x64.zip', 'sha512', '24b670ad3d923bfcf47df6c3b034152398b42f6dbc388e10d783aee1cfb5e5817d399fc0ae2a12cfa822a55e61d34830ccb15c50ef6efee437ab874bb7c79430'),
    'wix314.zip': ('https://github.com/wixtoolset/wix3/releases/download/wix3141rtm/wix314-binaries.zip', 'sha256', '6ac824e1642d6f7277d0ed7ea09411a508f6116ba6fae0aa5f2c7daa2ff43d31'),
}


def digest(file, algorithm='sha256'):
    h=hashlib.new(algorithm)
    with file.open('rb') as stream:
        for chunk in iter(lambda:stream.read(1024*1024), b''):
            h.update(chunk)
    return h.hexdigest()


def dependency(name, folder, cache):
    url,algo,expected=ARCHIVES[name]
    installed=TOOLS/folder
    marker=installed/'.archive-digest'
    if marker.is_file() and marker.read_text('ascii')==expected:
        return installed
    cache.mkdir(parents=True,exist_ok=True)
    file=cache/name
    if not file.is_file():
        with tempfile.TemporaryDirectory(dir=cache) as temp:
            tmp=Path(temp)/name
            subprocess.run(['curl.exe','--fail','--location','--retry','3','--output',tmp,url],check=True)
            if digest(tmp,algo)!=expected:raise ValueError('Unexpected upstream digest: '+name)
            tmp.replace(file)
    if digest(file,algo)!=expected:raise ValueError('Unexpected cache digest: '+str(file))
    installed.mkdir(parents=True,exist_ok=True)
    with zipfile.ZipFile(file) as archive:
        if name=='templates.tpz':
            for flavor in ('release','debug'):
                for suffix in ('.exe','_console.exe'):
                    n='windows_'+flavor+'_x86_64'+suffix
                    with archive.open('templates/'+n) as src,(installed/n).open('wb') as dst:
                        shutil.copyfileobj(src,dst)
        else:archive.extractall(installed)
    marker.write_text(expected,encoding='ascii')
    return installed


def main():
    ap=argparse.ArgumentParser(description=__doc__)
    ap.add_argument('--cache',type=Path,default=WORK/'downloads',help='Verified download archives')
    ap.add_argument('--feed',type=Path,help='Optional offline NuGet source with .NET runtime packs')
    ap.add_argument('--host-only',action='store_true',help='Build the desktop engine without the installer')
    args=ap.parse_args()
    if os.name!='nt':raise SystemExit('The release target requires Windows x64.')
    sdk=dependency('dotnet.zip','dotnet',args.cache)
    engine_dir=dependency('godot.zip','godot',args.cache)
    dependency('templates.tpz','templates',args.cache)
    engine=next(engine_dir.rglob('*_console.exe'))
    project=WORK/'engine'
    # Godot caches external resource UIDs in compiled scenes. Reimport a clean copy each build.
    if project.resolve().parent!=WORK.resolve():raise ValueError('Unexpected build directory')
    if project.exists():shutil.rmtree(project)
    shutil.copytree(ROOT/'pet',project,ignore=shutil.ignore_patterns('.godot','obj','bin'))
    env=dict(os.environ,DOTNET_ROOT=str(sdk),DOTNET_ROOT_X64=str(sdk),DOTNET_CLI_HOME=str(WORK/'cli'),
             NUGET_PACKAGES=str(WORK/'packages'),NuGetAudit='false',DOTNET_NOLOGO='1',DOTNET_CLI_TELEMETRY_OPTOUT='1',
             DOTNET_SKIP_FIRST_TIME_EXPERIENCE='1',DOTNET_GENERATE_ASPNET_CERTIFICATE='false',
             MSBUILDDISABLENODEREUSE='1',UseSharedCompilation='false',DOTNET_CLI_DO_NOT_USE_MSBUILD_SERVER='1')
    env['PATH']=str(sdk)+os.pathsep+env['PATH']
    import xml.etree.ElementTree as ET
    config=ET.Element('configuration')
    sources=ET.SubElement(config,'packageSources');ET.SubElement(sources,'clear')
    ET.SubElement(sources,'add',key='runtime',value=str(args.feed.resolve()) if args.feed else 'https://api.nuget.org/v3/index.json')
    ET.ElementTree(config).write(project/'NuGet.Config',encoding='utf-8',xml_declaration=True)
    subprocess.run([sdk/'dotnet.exe','restore','DesktopProbe.csproj','-r','win-x64','--locked-mode',
                    '-p:Configuration=ExportRelease','-p:NuGetAudit=false'],env=env,cwd=project,check=True)
    target=WORK/'host'
    target.mkdir(exist_ok=True)
    with (WORK/'engine-export.log').open('w',encoding='utf8') as log:
        for options in (['--import'],['--export-release','Windows Desktop',str(target/'DesktopProbe.exe'),'--quit']):
            subprocess.run([engine,'--headless','--path',project,*options],cwd=project,env=env,stdout=log,stderr=subprocess.STDOUT,check=True,timeout=300)
    logtext=(WORK/'engine-export.log').read_text(encoding='utf8',errors='replace')
    if 'ERROR:' in logtext:raise RuntimeError('Godot reported an error; see work/engine-export.log')
    shutil.copyfile(project/'override.cfg',target/'override.cfg')
    manifest={'physicalLoop':True}
    for key,name in [('exeSha256','DesktopProbe.exe'),('pckSha256','DesktopProbe.pck'),
                     ('overrideSha256','override.cfg'),('candidateDllSha256','data_DesktopProbe_windows_x86_64/DesktopProbe.dll')]:
        manifest[key]=digest(target/name)
    (target/'skin-host.json').write_text(json.dumps(manifest,indent=2),encoding='utf8')
    if not args.host_only:
        wix=dependency('wix314.zip','wix314',args.cache)
        subprocess.run([sys.executable,ROOT/'tools/distribution/package.py','--host',target,'--wix',wix,
                        '--default-skin',ROOT/'assets/default.png'],cwd=ROOT,env=env,check=True)


if __name__=='__main__':
    main()
