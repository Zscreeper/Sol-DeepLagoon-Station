"""Import the supplied MOLOT portal device's separate runtime layers at the pinned revision."""
import json
import subprocess
import sys
from pathlib import Path
from import_assets import convert

source = Path(sys.argv[1]).resolve()
manifest = json.loads(Path(__file__).with_name('assets-molot.json').read_text(encoding='utf-8'))
assert subprocess.check_output(['git', '-C', str(source), 'rev-parse', 'HEAD'], text=True).strip() == manifest['revision']
manifest['authors'] += ', Moltov (Hyperstation 13)'
base = 'modular_sand/icons/obj/fleshlight.dmi'
states = {'icon': [base, 'unpaired'], 'paired': [base, 'paired'], 'box': [base, 'box']}
for layer in ('sleeve_normal sleeve_lizard sleeve_avian sleeve_slime sleeve_akula sleeve_fluff '
              'mouth mouth_lips anus vag vag_puffy vag_gaping vag_spade vag_feline vag_equine '
              'vag_cervine vag_sergal vag_cloacal vag_hemi').split():
    states[layer] = [base, 'portal_' + layer]
for layer in 'penis hemi tapered knotted humanthick flared tentacle'.split():
    states[layer] = ['modular_sand/icons/obj/dildo.dmi', layer]
convert(source, {'id': 'Studio/PortalHandset', 'states': states}, manifest)
