"""Downloads the two fonts into ../fonts from Google Fonts, holding only the letters the logo draws (texts.letters()).

Run it after changing the name or the tagline in texts.py, then build.py. `python fetch_fonts.py <folder>` writes
elsewhere. Both fonts are under the SIL Open Font License 1.1 (../fonts/OFL-*.txt), which allows them in a logo.
"""
import os, re, sys, urllib.parse, urllib.request
sys.path.insert(0, os.path.dirname(os.path.abspath(__file__)))
import texts

OUT = sys.argv[1] if len(sys.argv) > 1 else texts.FONTS_DIR


def fetch(font):
    file, family, weight = font
    query = urllib.parse.urlencode({'family': f'{family}:wght@{weight}', 'text': texts.letters()})
    # without a browser's User-Agent, Google Fonts answers with a TrueType file
    css = urllib.request.urlopen(f'https://fonts.googleapis.com/css2?{query}').read().decode()
    url = re.search(r"src: url\((.+?)\) format\('truetype'\)", css).group(1)
    data = urllib.request.urlopen(url).read()
    with open(os.path.join(OUT, file), 'wb') as fh:
        fh.write(data)
    print(f'{file}: {family} {weight}, {len(data)} bytes')


os.makedirs(OUT, exist_ok=True)
for font in (texts.NAME_FONT, texts.TAG_FONT):
    fetch(font)
