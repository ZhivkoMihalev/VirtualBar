"""After export_png.cjs: turns og-image.png into og-image.jpg (quality 90, about 40 KB instead of about 600 KB) and
saves the apple-touch icon and the email logo again with PNG optimisation (#251). Needs Pillow.

Run it from anywhere: `python optimize_images.py [folder]`; the folder defaults to VirtualBar.Web/public/brand.
"""
import os, sys
from PIL import Image

HERE = os.path.dirname(os.path.abspath(__file__))
BRAND = sys.argv[1] if len(sys.argv) > 1 else os.path.join(HERE, '..', '..', '..', 'VirtualBar.Web', 'public', 'brand')

png = os.path.join(BRAND, 'og-image.png')
Image.open(png).convert('RGB').save(os.path.join(BRAND, 'og-image.jpg'), quality=90, optimize=True, progressive=True)
os.remove(png)
for name in ('apple-touch-icon.png', 'caskly-email-logo.png'):
    file = os.path.join(BRAND, name)
    Image.open(file).save(file, optimize=True)
for name in ('favicon-32.png', 'apple-touch-icon.png', 'og-image.jpg', 'caskly-email-logo.png'):
    print(f'{name}: {os.path.getsize(os.path.join(BRAND, name))} bytes')
