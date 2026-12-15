from pathlib import Path
import base64,gzip,hashlib,zipfile
here=Path(__file__).resolve().parent;root=here.parent
binary=(root/'Server-Linux/FlotsamServer').read_bytes();sha=hashlib.sha256(binary).hexdigest();template=(here/'install.template.sh').read_text(encoding='utf8').replace('@SHA@',sha)
script=template.rstrip().encode()+b'\n'+base64.encodebytes(gzip.compress(binary,compresslevel=2,mtime=0));dest=root/'Release'/'SharedSea-Linux-x64.zip'
(dest.parent/'install.sh').write_bytes(script)
info=zipfile.ZipInfo('install.sh');info.create_system=3;info.external_attr=0o100755<<16
with zipfile.ZipFile(dest,'w') as z:z.writestr(info,script,compress_type=zipfile.ZIP_DEFLATED,compresslevel=1)
print('Server',sha,'ZIP',hashlib.sha256(dest.read_bytes()).hexdigest(),dest.stat().st_size)
