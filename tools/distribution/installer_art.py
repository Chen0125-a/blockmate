"""Render the setup bitmaps using the featured skin captured from the workbench."""
import os
from pathlib import Path

from PIL import Image, ImageDraw, ImageFont

HERE = Path(__file__).resolve().parent
ROOT = HERE.parent.parent
from brand_assets import mark

PAPER = '#ffffff'


def make():
    directory = HERE/'installer-art'
    directory.mkdir(exist_ok=True)
    dialog = Image.new('RGB',(493,312),PAPER)
    panel = Image.new('RGB',(164,312),'#f6f8fa')
    pen = ImageDraw.Draw(panel)
    logo=mark()
    panel.paste(logo,(15,17),logo)
    font=ImageFont.truetype(str(Path(os.environ['WINDIR'])/'Fonts/segoeuib.ttf'),16)
    pen.text((53,21),'Blockmate',fill='#1f2328',font=font)
    with Image.open(directory/'showcase.png') as image:
        pet=image.convert('RGBA')
    x, y = (panel.width-pet.width)//2, (panel.height-pet.height)//2
    pen.ellipse((x-6,y+pet.height-3,x+pet.width+6,y+pet.height+3),fill='#e1e5e9')
    panel.paste(pet,(x,y),pet)
    pen.line((163,0,163,311),fill='#e2e6ea')
    dialog.paste(panel,(0,0))
    dialog.save(directory/'dialog.bmp')
    banner=Image.new('RGB',(493,58),PAPER)
    banner.paste(logo,(445,12),logo)
    banner.save(directory/'banner.bmp')


if __name__=='__main__': make()
