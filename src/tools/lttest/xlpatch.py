# zmienia jedną liczbę na arkuszu (kopia testowa xlsx): python xlpatch.py <xlsx> <nazwa arkusza>
import sys, re, zipfile, shutil, os
path, sheet = sys.argv[1], sys.argv[2]
z = zipfile.ZipFile(path)
wb = z.read('xl/workbook.xml').decode('utf-8')
rels = z.read('xl/_rels/workbook.xml.rels').decode('utf-8')
m = re.search(r'<sheet [^>]*name="' + re.escape(sheet) + r'"[^>]*r:id="([^"]+)"', wb)
rid = m.group(1)
target = re.search(r'Id="' + rid + r'"[^>]*Target="([^"]+)"', rels) or re.search(r'Target="([^"]+)"[^>]*Id="' + rid + '"', rels)
sp = 'xl/' + target.group(1).lstrip('/').replace('xl/', '')
xml = z.read(sp).decode('utf-8')
# pierwsza komórka z liczbą (bez typu t=, bez formuły) od wiersza 6 w dół
for c in re.finditer(r'<c r="([A-Z]+)(\d+)"((?:(?!t=)[^>])*)><v>([0-9.]+)</v></c>', xml):
    if int(c.group(2)) >= 6:
        old = c.group(4); new = str(int(float(old)) + 1000) if '.' not in old else str(float(old) + 1000)
        xml = xml[:c.start()] + c.group(0).replace('<v>' + old + '</v>', '<v>' + new + '</v>') + xml[c.end():]
        print('cell', c.group(1) + c.group(2), old, '->', new, 'in', sp)
        break
tmp = path + '.tmp'
with zipfile.ZipFile(path) as zin, zipfile.ZipFile(tmp, 'w', zipfile.ZIP_DEFLATED) as zout:
    for it in zin.infolist():
        zout.writestr(it, xml.encode('utf-8') if it.filename == sp else zin.read(it.filename))
z.close(); os.replace(tmp, path)
