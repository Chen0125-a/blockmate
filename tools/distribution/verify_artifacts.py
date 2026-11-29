"""Independently decompile and compare the shipped MSI's install tree with the portable ZIP."""
import argparse
import hashlib
import json
import subprocess
import tempfile
from pathlib import Path
import xml.etree.ElementTree as ET
import zipfile


def check(msi, portable, wix):
    def sha(data): return hashlib.sha256(data).hexdigest()
    ns='{http://schemas.microsoft.com/wix/2006/wi}'
    with tempfile.TemporaryDirectory(prefix='blockmate-msi-audit-') as d:
        scratch=Path(d); xml=scratch/'unpacked.wxs'
        setup_hash=None
        if msi.suffix.lower()=='.exe':
            setup_hash=sha(msi.read_bytes())
            extracted=scratch/'Blockmate.msi'
            subprocess.run(['powershell.exe','-NoProfile','-File',Path(__file__).with_name('Extract-Payload.ps1'),'-Setup',msi,'-Destination',extracted],check=True)
            msi=extracted
        cmd=[wix/'dark.exe','-nologo','-x',scratch/'extracted','-o',xml,msi]
        subprocess.run(cmd,check=True,stdout=subprocess.PIPE,stderr=subprocess.STDOUT)
        tree=ET.parse(xml)
        install=tree.find('.//'+ns+"Directory[@Id='INSTALLFOLDER']")
        if install is None: raise ValueError('No installed product directory')
        payload={}
        def visit(directory, prefix):
            for component in directory.findall(ns+'Component'):
                for f in component.findall(ns+'File'):
                    file=prefix+f.attrib['Name']
                    if file in payload: raise ValueError('Duplicate target: '+file)
                    payload[file]=sha(Path(f.attrib['Source']).read_bytes())
            for child in directory.findall(ns+'Directory'):
                visit(child,prefix+child.attrib['Name']+'/')
        visit(install,'Blockmate/')
        if setup_hash and (any(Path(n).suffix.lower() in {'.html','.css','.js','.ps1','.py'} for n in payload)
                          or any('Blockmate/'+f not in payload for f in ['assets/blockmate.png','assets/blockmate.ico','SkinStudio.exe'])):
            raise ValueError('Unexpected browser/development files or incomplete native payload')
        with zipfile.ZipFile(portable) as z:
            if set(z.namelist())!=set(payload) or len(z.infolist())!=len(payload):
                raise ValueError('File tree mismatch between MSI and ZIP')
            for name,expected in payload.items():
                if sha(z.read(name))!=expected: raise ValueError('MSI/ZIP differ at '+name)
        return {'pass':True,'files':len(payload),'setupSha256':setup_hash,'msiSha256':sha(msi.read_bytes()),'zipSha256':sha(portable.read_bytes()),'hostDllSha256':payload['Blockmate/data_DesktopProbe_windows_x86_64/DesktopProbe.dll']}


if __name__=='__main__':
    p=argparse.ArgumentParser(description=__doc__)
    for arg in ('msi','zip','wix','out'): p.add_argument('--'+arg,type=Path,required=True)
    a=p.parse_args(); report=check(a.msi.resolve(),a.zip.resolve(),a.wix.resolve())
    a.out.write_text(json.dumps(report,indent=2)+'\n',encoding='utf-8'); print(a.out)
