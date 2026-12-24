"""Makes the sample documents the self-test shows (python-docx, openpyxl, python-pptx, reportlab and Pillow)."""
import io, os, zipfile
from docx import Document
from docx.shared import Pt, RGBColor, Inches
from openpyxl import Workbook
from openpyxl.styles import Font, PatternFill
from pptx import Presentation
from pptx.util import Pt as PPt, Inches as PIn
from pptx.dml.color import RGBColor as PRGB
from reportlab.lib.pagesizes import A4
from reportlab.pdfgen import canvas
from PIL import Image, ImageDraw
import datetime
os.chdir(os.path.dirname(os.path.abspath(__file__)))
def pic(a, b, w=600, h=900):
    i = Image.new('RGB', (w, h), a); d = ImageDraw.Draw(i); d.ellipse((w * .15, h * .3, w * .85, h * .3 + w * .7), fill=b); d.rectangle((0, h * .08, w, h * .2), fill=b); o = io.BytesIO(); i.save(o, 'JPEG', quality=80); return o.getvalue()
d = Document(); d.add_heading('Moving house checklist', 0); d.add_paragraph('Everything to sort out before the end of March, in the order it needs doing.')
d.add_heading('Four weeks before', 1)
for t in ('Book the van and tell the neighbours', 'Order boxes, tape and labels', 'Cancel or move the broadband'): d.add_paragraph(t, style='List Bullet')
p = d.add_paragraph('The deposit is '); r = p.add_run('due on the 14th'); r.bold = True; r.font.color.rgb = RGBColor(0xC0, 0x20, 0x20); p.add_run(', so transfer it the week before.')
d.add_picture(io.BytesIO(pic('#24507c', '#f2b84b', 600, 260)), width=Inches(5)); d.add_heading('Costs', 1); t = d.add_table(rows=1, cols=3); t.style = 'Table Grid'
for c, x in zip(t.rows[0].cells, ('What', 'When', 'Cost')): c.text = x
for row in (('Van', '28 March', '£140'), ('Boxes', '3 March', '£35'), ('Cleaning', '30 March', '£90')):
    for c, x in zip(t.add_row().cells, row): c.text = x
d.save('Moving checklist.docx')
b = Workbook(); s = b.active; s.append(['Month', 'Rent', 'Food', 'Travel', 'Saved', 'Paid on']); [setattr(c, 'font', Font(bold=True, color='FFFFFFFF')) or setattr(c, 'fill', PatternFill('solid', fgColor='FF1E6E46')) for c in s[1]]
for i, m in enumerate('January February March April May June July August'.split()): s.append([m, 820, 210 + i * 13.5, 64 + i * 4, 0.08 + i / 100, datetime.date(2026, i + 1, 3)]); s.cell(i + 2, 5).number_format = '0%'
s.column_dimensions['A'].width = 16; s.column_dimensions['F'].width = 13; b.save('Budget.xlsx')
q = Presentation(); l = q.slides.add_slide(q.slide_layouts[0]); l.background.fill.solid(); l.background.fill.fore_color.rgb = PRGB(0x14, 0x26, 0x46); l.shapes.title.text = 'Holiday photos 2026'; l.placeholders[1].text = 'Iceland, two weeks in June'
for ph, c in ((l.shapes.title, PRGB(255, 255, 255)), (l.placeholders[1], PRGB(0x8F, 0xC4, 0xFF))): ph.text_frame.paragraphs[0].runs[0].font.color.rgb = c
q.save('Holiday.pptx')
z = zipfile.ZipFile('Holiday.pptx'); keep = [(i, z.read(i)) for i in z.namelist() if 'thumbnail' not in i]; z.close()  # so Orbit has to draw the slide itself
with zipfile.ZipFile('Holiday.pptx', 'w', zipfile.ZIP_DEFLATED) as o: [o.writestr(n, x.replace(b'<Relationship Id="rId2" Type="http://schemas.openxmlformats.org/package/2006/relationships/metadata/thumbnail" Target="docProps/thumbnail.jpeg"/>', b'')) for n, x in keep]
c = canvas.Canvas('Boarding pass.pdf', pagesize=A4); c.setFillColorRGB(.1, .35, .7); c.rect(0, 742, 596, 100, fill=1, stroke=0); c.setFillColorRGB(1, 1, 1); c.setFont('Helvetica-Bold', 34); c.drawString(50, 780, 'Boarding pass'); c.setFillColorRGB(.1, .1, .1); c.setFont('Helvetica', 15)
for i, x in enumerate(('London to Reykjavik', '12 June 2026, 07:45', 'Gate opens at 07:05', 'One cabin bag, up to 10 kg')): c.drawString(50, 690 - i * 26, x)
c.showPage(); c.drawString(50, 700, 'page two'); c.save()
with zipfile.ZipFile('Volume 01.cbz', 'w') as o: o.writestr('Volume 01/010.jpg', pic('#333', '#888')); o.writestr('Volume 01/2.jpg', pic('#7b2d5e', '#ffd9a0')); o.writestr('__MACOSX/1.jpg', b'no')
with zipfile.ZipFile('Volume 02.cbr', 'w') as o: o.writestr('001.jpg', pic('#1f5e54', '#f3f0d8'))
with zipfile.ZipFile('A light novel.epub', 'w') as o:
    o.writestr('mimetype', 'application/epub+zip'); o.writestr('META-INF/container.xml', '<container xmlns="urn:oasis:names:tc:opendocument:xmlns:container"><rootfiles><rootfile full-path="OEBPS/content.opf"/></rootfiles></container>'); o.writestr('OEBPS/content.opf', '<package xmlns="http://www.idpf.org/2007/opf"><metadata><meta name="cover" content="c1"/></metadata><manifest><item id="x" href="images/z.jpg" media-type="image/jpeg"/><item id="c1" href="images/front%20cover.jpg" media-type="image/jpeg"/></manifest></package>'); o.writestr('OEBPS/images/front cover.jpg', pic('#c94f4f', '#fff3e0')); o.writestr('OEBPS/images/z.jpg', pic('#000', '#111', 1600, 1600))
