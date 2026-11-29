"""Blockmate's pixel mark. Draw on a 32-unit grid so the tray silhouette survives at 16px."""
from pathlib import Path
from PIL import Image, ImageDraw

INK = '#25243d'
FACE = '#c9c1ff'
SIDE = '#8e83d8'
LIGHT = '#fff6dc'
GOLD = '#ffb879'

def mark(studio=False):
    image = Image.new('RGBA',(32,32))
    p = ImageDraw.Draw(image)
    p.rounded_rectangle((0,0,31,31),radius=6,fill=INK)
    p.polygon([(4,10),(18,5),(27,8),(13,13)],fill=LIGHT)
    p.polygon([(4,10),(14,13),(14,25),(4,21)],fill=SIDE)
    p.polygon([(14,13),(27,8),(27,20),(14,25)],fill=FACE)
    p.rectangle((16,15,18,18),fill=INK)
    p.rectangle((23,13,25,16),fill=INK)
    if studio:
        p.polygon([(4,25),(17,12),(20,15),(7,28),(3,29)],fill=GOLD)
        p.polygon([(3,29),(4,25),(7,28)],fill=LIGHT)
    else:
        p.rectangle((2,22,10,24),fill=GOLD)
        p.rectangle((2,25,5,27),fill=GOLD)
    return image

def write(directory):
    directory=Path(directory)
    for studio, name in ((False,'Blockmate'),(True,'Studio')):
        image=mark(studio).resize((256,256),Image.Resampling.NEAREST)
        sizes=[(s,s) for s in (16,20,24,32,40,48,64,128,256)]
        image.save(directory/(name+'.ico'),sizes=sizes,append_images=[
            image.resize(s,Image.Resampling.NEAREST) for s in sizes[:-1]])
        if not studio:image.resize((64,64),Image.Resampling.NEAREST).save(directory/'blockmate.png')

if __name__=='__main__':
    write(Path(__file__).parent/'installer-art')
