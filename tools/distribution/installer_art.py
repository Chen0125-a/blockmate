"""Render the setup bitmaps using the featured skin captured from the workbench."""
import os
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
from brand_assets import mark, write as write_icons, INK, GOLD

PAPER = '#fbfaf7'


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
    pet=Image.open(directory/'showcase.png').convert('RGBA')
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
