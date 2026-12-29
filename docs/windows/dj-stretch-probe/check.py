import ctypes as c, math, sys
f=c.c_float
run=c.CDLL(sys.argv[1]).stretch_probe
run.argtypes=[c.POINTER(f),c.c_int,c.POINTER(f),c.c_int,c.c_int,c.POINTER(c.c_int)]
for rate in [44100,48000]:
    n=3*rate
    signal=(f*n)(*(.25*math.sin(math.tau*440*i/rate) for i in range(n)))
    for speed in [.96,1.04]:
        m=round(n/speed)
        result=(f*m)()
        delay=(c.c_int*2)()
        assert run(signal,n,result,m,rate,delay)==0
        assert all(map(math.isfinite,result))
        # Ignore edge transients; average the interpolated rising crossings.
        edges=[i-result[i]/(result[i+1]-result[i]) for i in range(rate//2,m-rate//2)
               if result[i]<=0<result[i+1]]
        hz=(len(edges)-1)*rate/(edges[-1]-edges[0])
        print(rate,speed,n,m,list(delay),round(hz,3))
        assert abs(hz-440)<1 and max(result)>.1
        assert run(signal,n,result,0,rate,delay)==-1
