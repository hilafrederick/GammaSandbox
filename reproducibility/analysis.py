"""Reconstruct the numerical results from the archived GammaSandbox channel data."""
from pathlib import Path
import csv
from math import sqrt, hypot, isclose

ROOT = Path(__file__).resolve().parent
N = 1_000_000
Y = (0.9985, 0.9998)
CO = ("nai100", "nai10", "nai1", "well", "ge100", "ge10", "ge1")
FILL = ("air", "water", "silica15", "silica20")

def read(name):
    with (ROOT / (name + ".csv")).open(encoding="utf-8-sig") as f:
        return list(csv.DictReader(f))

def integrate(y, row):
    # Left sideband, peak and right sideband, all endpoints inclusive.
    a,b,l,h,c,d = [int(row[k]) for k in
        ("left_min","left_max","peak_min","peak_max","right_min","right_max")]
    assert 0 <= a <= b < l <= h < c <= d < len(y)
    width = h-l+1
    wl = width * (c+d-l-h)/(c+d-a-b)
    wr = width - wl
    gross = sum(y[l:h+1])
    left, right = sum(y[a:b+1]), sum(y[c:d+1])
    fl, fr = wl/(b-a+1), wr/(d-c+1)
    return gross - fl*left - fr*right, sqrt(gross + fl**2*left + fr**2*right)

def check(name):
    spectrum, rows = read(name), read(name + "_roi")
    assert len(spectrum) in (2048,8192)
    assert all(int(r["channel"]) == k and
               float(r["center_keV"]) == (k+0.5)*3000/len(spectrum)
               for k,r in enumerate(spectrum))
    y = [int(r["broadened"]) for r in spectrum]
    for row in rows:
        assert int(row["histories"]) == N and row["run"] == name
        vals = integrate(y,row)
        for v,k in zip(vals,("net","u_net")):
            assert isclose(v,float(row[k]),abs_tol=1e-7), (name,v,row)
    return y,rows

def ratio(x,y):
    a,u = x
    b,v = y
    return a/b, hypot(u/b,a*v/b**2)

def scale(x,k):
    return x[0]*k, x[1]*k

def efficiency(row,den):
    return scale((float(row["net"]),float(row["u_net"])),100/den)

def co_results():
    for case in CO:
        yd,rd = check(case+"_decay")
        ys,rs = check(case+"_single")
        lines = []
        for i in range(2):
            dec = efficiency(rd[i],N*Y[i])
            single = efficiency(rs[i],N*Y[i]/sum(Y))
            # Sensitivity to using the same windows on both spectra.
            same = scale(integrate(yd,rs[i]),100/(N*Y[i]))
            lines.append((dec,single,ratio(single,dec),ratio(single,same)))
        yield case, lines, integrate(yd,rd[2])

def matrix_results():
    result = {}
    for case in FILL:
        _, rows = check(case)
        _, mono = check(case+"_mono")
        result[case] = [efficiency(r,N/len(rows)) for r in rows]
        result[case][3] = efficiency(mono[0],N)
        result[case].append(efficiency(rows[3],N/len(rows)))
    return [float(r["energy_keV"]) for r in rows]+[661.66],result

def fmt(x):
    return "%.4f +/- %.4f"%x

if __name__ == "__main__":
    print("Case and net sum counts. Each line gives decay efficiency (%), single efficiency (%), C and C with common windows.")
    for case, lines, area in co_results():
        print(case, fmt(area))
        for line in lines:
            print("    ", "    ".join(map(fmt,line)))
    print("Matrix efficiency (%) and silica/water ratios. Final row is the seven-line 661.66 keV estimate.")
    energies, eff = matrix_results()
    for i,e in enumerate(energies):
        a,b,c,d = [eff[k][i] for k in FILL]
        print(e, *map(fmt, (a,b,c,d,ratio(c,b),ratio(d,b))))
    a,b = 25388,22989
    print("Angular test", fmt(ratio((a,sqrt(a)),(b,sqrt(b)))))
    integral = lambda x: x+x**3/24+x**5/120
    print("Ideal ratio", (integral(1)-integral(.7))/integral(.3))
    for window,obs in ((100,1630),(1000,6938)):
        print("Po-212 window (ns), observed, expected",window,obs/7671,1-2**(-window/294.3))

