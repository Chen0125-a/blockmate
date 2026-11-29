"""Render the setup bitmaps from our default atlas with the studio's actual 3D preview."""
import os
import subprocess
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
from brand_assets import mark, write as write_icons, INK, GOLD

PAPER = '#fbfaf7'


def render_pet():
    pixels = Image.open(ROOT/'assets/default.png').convert('RGBA')
    model = HERE/'design/atlas-preview.js'
    # Render the same six surfaces used in the editor, on a transparent background.
    js = "require(process.argv[1]);const p=require('fs').readFileSync(0);process.stdout.write(Buffer.from(SkinModel.render(p,136,180,-0.47,0.12)));"
    raster = subprocess.run(['node','-e',js,str(model)], input=pixels.tobytes(), stdout=subprocess.PIPE,check=True).stdout
    image = Image.frombytes('RGBA', (136,180), raster)
    return image.crop(image.getbbox())


def make():
    directory = HERE/'installer-art'
    directory.mkdir(exist_ok=True)
    dialog = Image.new('RGB',(493,312),PAPER)
    write_icons(directory)
    panel = Image.new('RGB',(164,312),INK)
    pen = ImageDraw.Draw(panel)
    logo=mark()
    panel.paste(logo,(12,13),logo)
    font=ImageFont.truetype(str(Path(os.environ['WINDIR'])/'Fonts/segoeuib.ttf'),16)
    pen.text((49,17),'Blockmate',fill='#f7f3eb',font=font)
    # Frame and a stepped work area keep the installer recognisable at 100% DPI.
    pen.rounded_rectangle((17,80,179,258),radius=12,fill='#595279',outline='#a396c7',width=2)
    pen.line((18,105,160,105),fill='#a396c7',width=1)
    for x in [26,33,40]:pen.rectangle((x,91,x+2,93),fill='#e5ddf4')
    pen.polygon([(17,234),(73,225),(164,231),(164,257),(18,257)],fill='#756b95')
    pet=render_pet()
    panel.paste(pet,(64-pet.width//2,232-pet.height),pet)
    pen.rounded_rectangle((95,245,175,279),radius=7,fill='#c3b6e7')
    pen.rectangle((103,253,112,262),fill=INK)
    pen.rectangle((124,253,133,262),fill=INK)
    pen.rectangle((12,290,46,293),fill=GOLD)
    dialog.paste(panel,(0,0))
    dialog.save(directory/'dialog.bmp')
    banner=Image.new('RGB',(493,58),PAPER)
    banner.paste(logo,(445,12),logo)
    banner.save(directory/'banner.bmp')


if __name__=='__main__': make()
