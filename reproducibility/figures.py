"""Generate the vector plots in Figs. 1 and 2 from the supplied channel files."""
from analysis import FILL, ROOT, matrix_results, ratio, read
import numpy as np
import matplotlib
matplotlib.use("Agg")
import matplotlib.pyplot as plt
from matplotlib.ticker import FixedLocator, NullFormatter, ScalarFormatter

plt.rcParams.update({"font.size":8,"axes.labelsize":8.5,"legend.fontsize":7.6,
    "xtick.labelsize":7.5,"ytick.labelsize":7.5,"axes.linewidth":0.65,
    "xtick.direction":"in","ytick.direction":"in","xtick.minor.visible":True,
    "ytick.minor.visible":True,"xtick.top":True,"ytick.right":True,
    "xtick.major.width":0.65,"ytick.major.width":0.65,"pdf.fonttype":42,
    "legend.frameon":False,"mathtext.fontset":"dejavusans"})
blue,red,teal,gray = "#174A7C","#B43515","#006954","#4D4D4D"

def cobalt():
    fig,ax=plt.subplots(figsize=(3.73,1.96))
    fig.subplots_adjust(left=.158,right=.987,bottom=.206,top=.952)
    for label,run,norm,col in ((r"$^{60}$Co decay","decay",1.9983,red),
                              ("Single photons","single",1,blue)):
        v = [float(d["broadened"]) for d in read("nai10_"+run)]
        y = np.array(v).reshape(-1,4).sum(axis=1)/norm
        ax.stairs(y,np.linspace(0,3000,len(y)+1),color=col,label=label,lw=.68,baseline=None)
    ax.set(xlim=(0,2800),ylim=(0.75,13000),yscale="log",xlabel="Energy (keV)",
           ylabel=r"Counts / $10^6$ photons")
    ax.set_xticks(range(0,2800,500))
    ax.legend(loc="upper right",handlelength=1.65,handletextpad=.5,borderaxespad=.34,labelspacing=.27)
    ax.annotate("2505.7",xy=(2506,120),xytext=(2320,470),fontsize=7.2,
                ha="center",arrowprops=dict(arrowstyle="-",lw=.55,color="black"))
    fig.savefig(ROOT/"cobalt.pdf")
    plt.close(fig)

def transfer():
    energies,eff=matrix_results()
    x=np.array(energies[:-1])
    fig,(ax,bx)=plt.subplots(2,1,figsize=(3.95,2.95),sharex=True,
                             gridspec_kw={"height_ratios":[1.32,1.0],"hspace":0.10})
    fig.subplots_adjust(left=.145,right=.982,bottom=.140,top=.972)
    mat=(("Air",gray,"s","--"),("Water",teal,"^","-."),
         (r"SiO$_2$, 1.50 g cm$^{-3}$",blue,"o","-"),
         (r"SiO$_2$, 2.00 g cm$^{-3}$",red,"D",":"))
    for k,(label,col,mark,style) in zip(FILL,mat):
        y,u=np.array(eff[k][:-1]).T
        ax.errorbar(x,y,yerr=u,label=label,marker=mark,color=col,mec=col,
            ms=3.8,mfc="white",lw=.98,mew=.88,ls=style,capsize=2.0,elinewidth=.82)
        if k.startswith("silica"):
            t,s=np.array([ratio(a,b) for a,b in zip(eff[k][:-1],eff["water"][:-1])]).T
            bx.errorbar(x,t,yerr=s,label=label,marker=mark,color=col,mec=col,
                ms=4.1,mfc="white",lw=.90,mew=1.0,ls="none",capsize=2.4,elinewidth=.88)
    ax.set(ylim=(0.35,8.75), ylabel="Peak efficiency (%)")
    bx.set(ylim=(.68,1.14), ylabel="Rel. to water")
    bx.axhline(1,ls="--",color=gray,lw=.75,zorder=0)
    bx.set_xlabel("Photon energy (keV)")
    for i,a in enumerate((ax,bx)):
        a.set(xscale="log",xlim=(46,2240))
        a.xaxis.set_major_locator(FixedLocator([50,100,200,500,1000,2000]))
        a.xaxis.set_major_formatter(ScalarFormatter())
        a.xaxis.set_minor_formatter(NullFormatter())
        a.text(.028,.935 if not i else .92,["(b)","(c)"][i],transform=a.transAxes,
            va="top",fontsize=9.5,fontweight="bold")
        a.legend(loc="upper right" if not i else "lower right",borderaxespad=.55,
                 handletextpad=.45,handlelength=1.45,labelspacing=.24,fontsize=7.6)
    ax.tick_params(labelbottom=False)
    fig.savefig(ROOT/"matrix.pdf")
    plt.close(fig)

if __name__=="__main__":
    cobalt()
    transfer()

