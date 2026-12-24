"""Build dyeable LustWish RSIs without altering character loadout textures.

Run via import_assets.py with the pinned MOLOT checkout. One sheet per channel
keeps cloth opacity, highlights and species-specific feet independent of tint.
"""
import json
from pathlib import Path

from PIL import Image, ImageOps

TEXTURES = Path(__file__).resolve().parents[2] / 'Resources/Textures/_DeepLagoon'
STATION = {
    'FishnetBra': 'Top/fishnetbody',
    'FishnetBriefs': 'Bottom/fishnet',
    'FishnetKnee': 'Socks/fishnetknee',
    'FishnetThigh': 'Socks/fishnetthigh',
    'FishnetTights': 'Socks/fishnetfull',
    'LatexBra': 'Top/bralatex',
    'LatexBriefs': 'Bottom/latex',
}
MOLOT = {
    'LatexSocks': 'socks_latex',
    'LatexThigh': 'stockings_latex',
    'LatexTights': 'polypantyhose_thick',
    'GarterThin': 'polythin_garter',
    'GarterPlaid': 'polyplaidthin_garter',
    'GarterDotted': 'polydottedthin_garter',
    'GarterFaux': 'polyfauxthin_garter',
}


def save(item, sheets, credit):
    target = TEXTURES / 'LustWish' / (item + '.rsi')
    target.mkdir(exist_ok=True)
    metadata = {'version': 1, 'size': {'x': 32, 'y': 32}, 'license': 'CC-BY-SA-3.0',
                'copyright': credit, 'states': []}
    # In humanoid layer order the feet are above the jumpsuit. Split off only
    # their three rows so the rest stays beneath underwear, uniforms and shoes.
    for key, image in list(sheets.items()):
        if not key.startswith('equipped-SOCKS'):
            continue
        feet = Image.new('RGBA', image.size)
        for end in range(32, image.height + 1, 32):
            box = (0, end - 3, image.width, end)
            feet.paste(image.crop(box), box)
            image.paste((0, 0, 0, 0), box)
        sheets['foot-' + key] = feet
    for key, image in sheets.items():
        assert image.getbbox(), (item, key)
        image.save(target / (key + '.png'))
        state = {'name': key}
        if 'equipped-' in key:
            state['directions'] = 4
        metadata['states'].append(state)
    (target / 'meta.json').write_text(json.dumps(metadata, indent=2) + '\n', encoding='utf-8')


def neutral(image, floor):
    # Scale the visible range, not the transparent green matte in the old sheets.
    alpha = image.getchannel('A')
    grey = ImageOps.grayscale(image)
    visible = [i for i, count in enumerate(grey.histogram(mask=alpha)) if count]
    lo, hi = visible[0], visible[-1]
    result = grey.point(lambda x: floor + (x - lo) * (255 - floor) / max(1, hi - lo)).convert('RGBA')
    result.putalpha(alpha)
    return result


def read_dmi(root, path, state):
    from dmi_states import states
    with Image.open(root / path) as image:
        _, _, dirs, frames, offset = next(row for row in states(image.info['Description']) if row[0] == state)
        assert dirs == 4 and frames == 1
        sheet = Image.new('RGBA', (32, 128))
        for d in range(4):
            x = (offset + d) * 32 % image.width
            y = (offset + d) * 32 // image.width * 32
            sheet.paste(image.crop((x, y, x + 32, y + 32)), (0, 32 * d))
        return sheet


def latex(shape, source, straight_feet):
    # MOLOT's latex stockings use digitigrade feet in BOTH files. Transfer the
    # per-leg specular bands to the corresponding rows of the desired leg cut.
    result = Image.new('RGBA', shape.size)
    for y in range(shape.height):
        xs = [x for x in range(32) if shape.getpixel((x, y))[3]]
        if not xs:
            continue
        sx = [x for x in range(32) if source.getpixel((x, y))[3]]
        for i, x in enumerate(xs):
            if straight_feet is not None and y // 32 >= 2:
                # The human profile has one straight shin. Never sample either
                # of the two sloping legs from the digitigrade profile.
                foot = straight_feet.getpixel((x, y))
                sheen = {178: 90, 185: 100, 192: 145, 216: 155, 243: 242}
                value = foot[0] if foot[3] else sheen[shape.getpixel((x, y))[0]]
            elif sx:
                sample = sx[round(i * (len(sx) - 1) / max(1, len(xs) - 1))]
                value = source.getpixel((sample, y))[0]
            else:
                value = {185: 90, 216: 145}.get(shape.getpixel((x, y))[0], 255)
            result.putpixel((x, y), (value, value, value, 255))
    return result


def convert_lingerie(root, manifest):
    for item, folder in STATION.items():
        src = TEXTURES / 'Clothing/Under' / (folder + '.rsi')
        info = json.loads((src / 'meta.json').read_text(encoding='utf-8-sig'))
        assert info['license'] == 'CC-BY-SA-3.0'
        sheets = {}
        for state in info['states']:
            key = state['name']
            with Image.open(src / (key + '.png')) as image:
                sheets[key] = neutral(image.convert('RGBA'), 90 if item.startswith('Latex') else 135)
        save(item, sheets, f"{info['copyright']}. Neutral dye masks from _DeepLagoon/Clothing/Under/{folder}.rsi.")

    for item, state in MOLOT.items():
        sheets = {}
        sources = set()
        for digi in (False, True):
            def read(name):
                mod = 'sand' if name.endswith('_latex') else 'bluemoon'
                path = f"modular_{mod}/icons/mob/clothing/underwear{'_digi' if digi else ''}.dmi"
                sources.add(f"https://github.com/{manifest['repository']}/blob/{manifest['revision']}/{path} ({name})")
                return read_dmi(root, path, name)

            sheet = read(state)
            if item == 'LatexSocks':
                sheet = neutral(sheet, 90)
            elif item in ('LatexThigh', 'LatexTights'):
                cut = sheet if item == 'LatexTights' else read('polythin_thigh')
                feet = None if digi else neutral(read('socks_latex'), 90)
                sheet = latex(cut, neutral(read('stockings_latex'), 90), feet)
            key = 'equipped-SOCKS' + ('-reptilian' if digi else '')
            sheets[key] = sheet
            if item.startswith('Garter'):
                # The belt occupies rows 18..19, its thin suspenders end at 22.
                belt = Image.new('RGBA', sheet.size)
                for d in range(4):
                    box = (0, 32 * d, 32, 32 * d + 23)
                    belt.paste(sheet.crop(box), box)
                    sheet.paste((0, 0, 0, 0), box)
                sheets['trim-' + key] = belt
        # The donor uses the front view as the item icon. Center the two layers together.
        for prefix in ('', 'trim-'):
            if prefix + 'equipped-SOCKS' in sheets:
                front = sheets[prefix + 'equipped-SOCKS'].crop((0, 0, 32, 32))
                icon = Image.new('RGBA', (32, 32))
                top = sheets.get('trim-equipped-SOCKS', sheets['equipped-SOCKS']).getbbox()[1]
                icon.paste(front, (0, -(top // 2)))
                sheets[prefix + 'icon'] = icon
        save(item, sheets, manifest['authors'] + '. Converted to RSI, adapted leg shapes and dye layers. ' +
             '; '.join(sorted(sources)))
