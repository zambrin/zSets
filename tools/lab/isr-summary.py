"""Summarize isr-capture.ps1 output: which CPU ran each ISR (module, vector, MSI message) and DPCs per module.

Usage: python isr-summary.py <capture-dir>/isr.csv
"""
import collections,bisect,sys
imgs={}
isr=collections.defaultdict(collections.Counter); dpc=collections.defaultdict(collections.Counter)
for line in open(sys.argv[1],encoding='utf-8',errors='ignore'):
    f=[x.strip() for x in line.split(',')]
    if len(f)<21: continue
    try:
        if f[0]=='Image' and f[1] in ('DCStart','Load'):
            imgs[int(f[19],16)]=(int(f[20],16),line.rsplit(',',1)[1].strip().strip('"').split('\\')[-1])
        elif f[0]=='PerfInfo' and f[1] in ('ISR-MSI','ISR'):
            msg=f[24] if f[1]=='ISR-MSI' else '-'
            isr[(int(f[20],16),int(f[22]),msg)][int(f[11])]+=1
        elif f[0]=='PerfInfo' and f[1]=='DPC':
            dpc[int(f[20],16)][int(f[11])]+=1
    except Exception as e: pass
bases=sorted(imgs)
def mod(a):
    i=bisect.bisect_right(bases,a)-1
    if i>=0 and a<bases[i]+imgs[bases[i]][0]: return imgs[bases[i]][1]+'+'+hex(a-bases[i])
    return hex(a)
print('ISR: module, vector, msg -> total, cpu counts')
for (r,v,m),c in sorted(isr.items(),key=lambda kv:-sum(kv[1].values()))[:25]:
    print(f'{mod(r):34s} vec 0x{v:02X} msg {m:>3} n {sum(c.values()):6d}', dict(c.most_common(6)))
print('DPC by module:')
dm=collections.defaultdict(collections.Counter)
for r,c in dpc.items(): dm[mod(r).split('+')[0]].update(c)
for m,c in sorted(dm.items(),key=lambda kv:-sum(kv[1].values()))[:10]:
    print(f'{m:30s} {sum(c.values()):6d}', dict(c.most_common(8)))
