"""The logo's texts and fonts, shared by build.py and fetch_fonts.py."""
import os

NAME = 'caskly.bar'
TAGLINE = 'COLLECT  •  TRADE  •  ENJOY'

FONTS_DIR = os.path.join(os.path.dirname(os.path.abspath(__file__)), '..', 'fonts')

# The file in fonts/, and the Google Fonts family and weight it is fetched as (both SIL Open Font License 1.1).
NAME_FONT = ('LibreCaslonText-Regular.ttf', 'Libre Caslon Text', 400)
TAG_FONT = ('Cinzel-Medium.ttf', 'Cinzel', 500)


def letters():
    """Every character the logo draws: the fonts in fonts/ hold only these."""
    return ''.join(sorted(set(NAME + TAGLINE)))


def font_path(font):
    return os.path.join(FONTS_DIR, font[0])
