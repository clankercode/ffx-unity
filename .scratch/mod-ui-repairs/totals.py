"""Totals and failures of the newest EditMode result file (or the one given)."""
import glob, os, sys
import xml.etree.ElementTree as ET
p = sys.argv[1] if len(sys.argv) > 1 else max(glob.glob('.scratch/unity-EditMode.*.xml'), key=os.path.getmtime)
r = ET.parse(p).getroot()
print(os.path.basename(p), {k: r.get(k) for k in ('result', 'total', 'passed', 'failed', 'skipped', 'inconclusive')})
for c in r.iter('test-case'):
    if c.get('result') == 'Failed':
        m = c.find('failure/message')
        print('FAIL', c.get('fullname'), '\n    ', ' '.join((m.text or '').split())[:420])
