# Draws docs/images/presentation-path*.svg (zSets own drawing). Usage: python3 tools/docs/presentation-path-diagram.py docs/images
import sys
W,H=1400,670
cols=[40,260,480,760,990,1170]
NW=[180,170,210,170,160,200]
nodes={
 'flip':(0,150,'Flip model swap chain','DXGI flip (D3D11/12)'),
 'blt':(0,430,'BitBlt swap chain','legacy (D3D9/D3D11)'),
 'fse':(1,100,'Exclusive fullscreen',''),
 'bfw':(1,290,'Borderless fullscreen',''),
 'win':(1,480,'Window',''),
 'fso':(2,150,'Fullscreen Optimizations','FSE turned into flip'),
 'nofso':(2,50,'FSO disabled','game owns the display'),
 'native':(2,260,'Flip model','already DWM friendly'),
 'wopt':(2,370,'Windowed optimizations','Windows 11 upgrades BitBlt'),
 'noopt':(2,490,'No optimizations','BitBlt kept'),
 'mpo':(3,170,'MPO plane free','overlay plane assigned'),
 'nompo':(3,330,'No MPO plane','MPO off or unsupported'),
 'df':(4,225,'DirectFlip','swap chain scanned out'),
 'nodf':(4,420,'DirectFlip blocked','overlay app, size, scaling'),
 'hcif':(5,170,'Hardware Composed:','Independent Flip'),
 'hif':(5,280,'Hardware:','Independent Flip'),
 'legacy':(5,60,'Hardware:','Legacy Flip'),
 'cflip':(5,400,'Composed:','Flip'),
 'gdi':(5,510,'Composed:','Copy with GPU/CPU GDI'),
}
quality={'hcif':'good','hif':'good','legacy':'ok','cflip':'warn','gdi':'bad'}
links=[('flip','fse'),('flip','bfw'),('flip','win'),('blt','fse'),('blt','bfw'),('blt','win'),
 ('fse','fso'),('fse','nofso'),('bfw','native'),('win','native'),('bfw','wopt'),('win','wopt'),('bfw','noopt'),('win','noopt'),
 ('fso','mpo'),('fso','nompo'),('native','mpo'),('native','nompo'),('wopt','mpo'),('wopt','nompo'),
 ('mpo','df'),('mpo','nodf'),('nompo','df'),('nompo','nodf'),
 ('df','hcif'),('df','hif'),('nodf','cflip'),('nofso','legacy'),('noopt','gdi')]
NH=56
C={'good':'#2e9e5b','ok':'#8fae3a','warn':'#d29b22','bad':'#c4473a','node':'#3b4a63','link':'#9aa6b8','hl':'#2f7de1'}
def box(k):
    c,y,_,_=nodes[k]; return cols[c],y,NW[c]
def svg(path,title,sub,fname):
    hl=set(zip(path,path[1:])); hn=set(path)
    o=[f'<svg xmlns="http://www.w3.org/2000/svg" width="{W}" height="{H}" viewBox="0 0 {W} {H}" font-family="Segoe UI, Helvetica, Arial, sans-serif">',
       f'<rect width="{W}" height="{H}" rx="16" fill="#f7f8fa"/>',
       f'<text x="40" y="34" font-size="20" font-weight="600" fill="#1d2433">{title}</text>',
       f'<text x="40" y="56" font-size="13" fill="#5b6678">{sub}</text>']
    heads=['Swap chain','Window mode','Windows layer','MPO','DirectFlip','Present mode (PresentMon)']
    for i,h in enumerate(heads):
        o.append(f'<text x="{cols[i]}" y="{H-14}" font-size="12" fill="#7a8496">{h}</text>')
    o.append('<g transform="translate(0,26)">')
    for a,b in links:
        x1,y1,w1=box(a); x2,y2,_=box(b)
        sx=x1+w1; sy=y1+NH/2; ex=x2; ey=y2+NH/2; m=(sx+ex)/2
        on=(a,b) in hl
        col=C['hl'] if on else C['link']; sw=9 if on else 4; op=1 if on else (0.35 if path else 0.55)
        o.append(f'<path d="M{sx},{sy} C{m},{sy} {m},{ey} {ex},{ey}" stroke="{col}" stroke-width="{sw}" fill="none" stroke-opacity="{op}" stroke-linecap="round"/>')
    for k,(c,y,t1,t2) in nodes.items():
        x=cols[c]; w=NW[c]
        fill=C[quality[k]] if k in quality else C['node']
        dim = path and k not in hn
        op=0.45 if dim else 1
        stroke=f' stroke="{C["hl"]}" stroke-width="4"' if k in hn else ''
        o.append(f'<g opacity="{op}"><rect x="{x}" y="{y}" width="{w}" height="{NH}" rx="10" fill="{fill}"{stroke}/>')
        if t2:
            o.append(f'<text x="{x+12}" y="{y+24}" font-size="13.5" font-weight="600" fill="#fff">{t1}</text><text x="{x+12}" y="{y+43}" font-size="12" fill="#e8ecf2">{t2}</text></g>')
        else:
            o.append(f'<text x="{x+12}" y="{y+34}" font-size="13.5" font-weight="600" fill="#fff">{t1}</text></g>')
    o.append('</g></svg>')
    open(fname,'w').write('\n'.join(o))
out=sys.argv[1]
svg([], 'How a frame reaches the display','Every route a D3D game can take. Green = the game flips straight to the display; amber/red = the Desktop Window Manager composes it.',out+'/presentation-path.svg')
svg(['flip','bfw','native','mpo','df','hcif'],'Example: your game\'s path','Flip model, borderless fullscreen, MPO plane free, DirectFlip engaged → Hardware Composed: Independent Flip (best case).',out+'/presentation-path-example-good.svg')
svg(['flip','win','native','nompo','nodf','cflip'],'Example: composed by DWM','Windowed, MPO off, DirectFlip blocked (e.g. an overlay app) → Composed: Flip. The app lists the likely causes next to the diagram.',out+'/presentation-path-example-composed.svg')
