"""Summarize an intsteer-capture.ps1 folder (tracerpt XML of Microsoft-Windows-Kernel-Interrupt-Steering).

Usage: python intsteer-summary.py <capture-dir> [<capture-dir> ...]
Prints, per interrupt vector, where steering retargeted it (P/E logical processors), the most common steering masks
and the P vs E share of ProcChange device-interrupt samples. P-cores are LPs 0-15 on the lab i7-14700K; pass
--p-lps N for another CPU.
"""
import collections
import re
import sys


def lps(mask, p_lps):
    m = int(mask, 16)
    return ','.join(('P' if i < p_lps else 'E') + str(i) for i in range(64) if m >> i & 1)


def read(path):
    raw = open(path, 'rb').read(2)
    enc = 'utf-16' if raw in (b'\xff\xfe', b'\xfe\xff') else 'utf-8'
    return open(path, encoding=enc, errors='ignore').read()


def main(argv):
    p_lps = 16
    if '--p-lps' in argv:
        i = argv.index('--p-lps')
        p_lps = int(argv[i + 1])
        del argv[i:i + 2]
    for d in argv:
        x = read(d + '/intsteer.xml')
        events = re.findall(r'<Event .*?</Event>', x, re.S)
        retarget = collections.defaultdict(collections.Counter)
        masks = collections.Counter()
        proc = collections.Counter()
        for e in events:
            f = dict(re.findall(r'<Data Name="([^"]+)">\s*([^<]*)</Data>', e))
            if 'InterruptSteeringStateRetarget' in e:
                key = (f['Gsiv'], f['Vector'], f['ServiceRoutine'][-5:])
                retarget[key][lps(f['NewTarget'], p_lps)] += 1
            elif 'InterruptSteeringMaskChange' in e:
                masks[f['Mask']] += 1
            elif 'InterruptSteeringProcChange' in e:
                proc[int(f['ProcIndex'])] += int(f['DeviceInterrupts'])
        print('=====', d, 'events', len(events))
        for key, c in sorted(retarget.items(), key=lambda kv: -sum(kv[1].values())):
            print('  gsiv/vector/isr', key, sum(c.values()), dict(c.most_common(8)))
        print('  masks', [(lps(m, p_lps), n) for m, n in masks.most_common(5)])
        total = sum(proc.values())
        if total:
            p = sum(v for k, v in proc.items() if k < p_lps)
            print('  ProcChange device interrupts: P %.0f%%  E %.0f%%' % (100 * p / total, 100 * (total - p) / total))
        else:
            print('  no steering events (steering off?)')


if __name__ == '__main__':
    main(sys.argv[1:])
