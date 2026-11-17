import collections, math
d=open(r"F:\桌面\3\ek_nk51\N.K\NK  5.1.exe","rb").read()
blob=d[0x80831:0x80831+2*1024*1024]   # 2MB sample
def ioc(b):
    c=collections.Counter(b); n=len(b)
    return sum(v*(v-1) for v in c.values())/(n*(n-1))
print("random baseline ioc ~", 1/256)
print("ioc(1)=", round(ioc(blob),6))
best=[]
for p in range(2,257):
    # average IoC across the p streams (sample-limited)
    tot=0
    for r in range(p):
        sub=blob[r::p]
        tot+=ioc(sub)
    best.append((tot/p,p))
best.sort(reverse=True)
print("top periods by avg stream IoC:", [(p, round(v,6)) for v,p in best[:8]])
# also chi-square-ish test: single byte xor -> distribution permuted, IoC unchanged.
print("byte histogram top:", collections.Counter(blob).most_common(5))
