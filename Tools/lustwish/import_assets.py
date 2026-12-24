"""Convert the explicitly listed WhiteMoon and MOLOT DMI states to RSI, preserving animation.

Run from the Station root: python Tools/lustwish/import_assets.py <WhiteMoon or MOLOT checkout>
Requires Pillow. The manifest records source paths, states, and output names.
"""
import json
import re
import subprocess
import sys
from pathlib import Path

from PIL import Image, ImageOps

ROOT = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(ROOT / 'Tools/body-customization'))
from dmi_states import states


def convert(source, entry, manifest):
    revision = manifest['revision']
    repo = manifest.get('repository', 'BlueMoon-Labs/WhiteMoon-Station')
    authors = manifest.get('authors', 'WhiteMoon / SPLURT / Bubber / Skyrat / tgstation contributors')
    target = ROOT / 'Resources/Textures/_DeepLagoon/LustWish' / (entry['id'] + '.rsi')
    target.mkdir(parents=True, exist_ok=True)
    metadata = []
    sources = []
    for output, spec in entry['states'].items():
        # Keep separately licensed Atlas exports intact when updating the WhiteMoon clothing layers.
        if isinstance(spec, dict) and 'external' in spec:
            with Image.open(target / (output + '.png')) as exported:
                assert exported.size == (32 * len(spec['delays'][0]), 32)
            metadata.append({'name': output, 'delays': spec['delays']})
            sources.append(spec['external'])
            continue
        # GAGS consists of ordinary DMI layers. Composite neutral layers before runtime tinting.
        parts = spec.get('layers') if isinstance(spec, dict) else None
        if parts:
            sheets = []
            for path, state in parts:
                temporary = dict(entry, id=entry['id'] + '-layer', states={output: [path, state]})
                convert(source, temporary, manifest)
                layer_dir = target.with_name(temporary['id'] + '.rsi')
                with Image.open(layer_dir / (output + '.png')) as layer:
                    sheets.append(layer.convert('RGBA'))
                layer_meta = json.loads((layer_dir / 'meta.json').read_text())
                sources.append(f'https://github.com/{repo}/blob/{revision}/{path} (state {state})')
            canvas = sheets[0]
            for layer in sheets[1:]:
                assert layer.size == canvas.size
                canvas = Image.alpha_composite(canvas, layer)
            canvas.save(target / (output + '.png'))
            metadata.append(layer_meta['states'][0])
            # Remove only the exact generated temporary files, never an arbitrary source path.
            (layer_dir / (output + '.png')).unlink()
            (layer_dir / 'meta.json').unlink()
            layer_dir.rmdir()
            continue
        region = spec.get('region') if isinstance(spec, dict) else None
        path, state = spec['source'] if region else spec
        with Image.open(source / path) as original:
            description = original.info['Description']
            image = original.convert('RGBA')
        width = int(re.search(r'width = (\d+)', description)[1])
        height = int(re.search(r'height = (\d+)', description)[1])
        assert (width, height) == tuple(entry.get('size', [32, 32])), path
        block, directions, frames, offset = next((b, d, f, o) for n, b, d, f, o in states(description) if n == state)
        assert directions in (1, 4, 8)
        columns = image.width // width
        sheet = Image.new('RGBA', (width * frames, height * directions))
        for direction in range(directions):
            for frame in range(frames):
                index = offset + frame * directions + direction
                x, y = index % columns * width, index // columns * height
                sheet.paste(image.crop((x, y, x + width, y + height)), (frame * width, direction * height))
        if region in ('fur', 'inner-ears'):
            # Only the ear interiors are pink. The warm grey fur shadows
            # (#B6ADAD) and every frame of the tail belong to the main layer.
            alpha = bytes(a if (r - g > 40) == (region == 'inner-ears') else 0
                          for r, g, _, a in sheet.getdata())
            sheet.putalpha(Image.frombytes('L', sheet.size, alpha))
        elif region:
            # The narrow collar uses warm gold for the clasp and cool blue for the band.
            assert region in ('clasp', 'band')
            alpha = bytes(a if (r > b) == (region == 'clasp') else 0
                          for r, _, b, a in sheet.getdata())
            sheet.putalpha(Image.frombytes('L', sheet.size, alpha))
        if entry.get('neutralize'):
            alpha = sheet.getchannel('A')
            grey = ImageOps.grayscale(sheet)
            if region == 'inner-ears':
                # Normalize the highlights so the selected tint stays bright.
                peak = max(i for i, count in enumerate(grey.histogram(mask=alpha)) if count)
                grey = grey.point(lambda value: value * 255 / peak)
            sheet = grey.convert('RGBA')
            sheet.putalpha(alpha)
        sheet.save(target / (output + '.png'))
        result = {'name': output}
        if directions != 1:
            result['directions'] = directions
        if frames > 1:
            delay = re.search(r'delay = ([\d.,]+)', block)
            values = [float(v) / 10 for v in delay[1].split(',')] if delay else [0.1] * frames
            if len(values) == 1:
                values *= frames
            # Some source DMIs have unused trailing delay entries.
            values = values[:frames]
            assert len(values) == frames and all(v > 0 for v in values), spec
            result['delays'] = [values] * directions
        metadata.append(result)
        sources.append(f'https://github.com/{repo}/blob/{revision}/{path} (state {state})')
    meta = {'version': 1, 'size': dict(zip(('x', 'y'), entry.get('size', [32, 32]))),
            'license': 'CC-BY-SA-3.0',
            'copyright': f'{authors}. Converted DMI to RSI; states renamed. Sources: ' + '; '.join(dict.fromkeys(sources)),
            'states': metadata}
    (target / 'meta.json').write_text(json.dumps(meta, indent=2) + '\n', encoding='utf-8')


if __name__ == '__main__':
    source = Path(sys.argv[1]).resolve()
    manifests = [json.loads(Path(__file__).with_name(name).read_text(encoding='utf-8'))
                 for name in ('assets.json', 'assets-molot.json')]
    revision = subprocess.check_output(['git', '-c', f'safe.directory={source.as_posix()}', '-C', str(source), 'rev-parse', 'HEAD'], text=True).strip()
    manifest = next((m for m in manifests if m['revision'] == revision), None)
    if manifest is None:
        raise SystemExit(f'No LustWish asset manifest for revision {revision}')
    for entry in manifest['assets']:
        convert(source, entry, manifest)
        print(entry['id'])
    if manifest.get('repository') == 'iamasay/MOLOT-BlueMoon-Station':
        from lingerie import convert_lingerie
        convert_lingerie(source, manifest)
