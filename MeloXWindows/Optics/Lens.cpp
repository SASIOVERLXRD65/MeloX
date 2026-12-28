// App-owned BGRA8 pixels only. One serialized caller per context.
#include <utility>
#include <new>
#include <d3d11.h>
#include <d3dcompiler.h>
#include <wrl/client.h>
#include <cstring>
using Microsoft::WRL::ComPtr;
#define CHECK(call) do { HRESULT hr_=(call); if(FAILED(hr_)) return hr_; } while(0)
struct Frame {
    UINT width=0,height=0;
    ComPtr<ID3D11Texture2D> input,output,read;
    ComPtr<ID3D11ShaderResourceView> srv;
    ComPtr<ID3D11UnorderedAccessView> uav;
};
struct Lens {
    ComPtr<ID3D11Device> dev;
    ComPtr<ID3D11DeviceContext> ctx;
    ComPtr<ID3D11ComputeShader> shader;
    ComPtr<ID3D11SamplerState> sampler;
    ComPtr<ID3D11Buffer> constants;
    Frame frame;
    HRESULT init(const void* code,UINT bytes,bool warp) {
        D3D_FEATURE_LEVEL level=D3D_FEATURE_LEVEL_11_0;
        CHECK(D3D11CreateDevice(nullptr,warp?D3D_DRIVER_TYPE_WARP:D3D_DRIVER_TYPE_HARDWARE,
            nullptr,0,&level,1,D3D11_SDK_VERSION,&dev,nullptr,&ctx));
        CHECK(dev->CreateComputeShader(code,bytes,nullptr,&shader));
        D3D11_SAMPLER_DESC s={};
        s.Filter=D3D11_FILTER_MIN_MAG_MIP_LINEAR;
        s.AddressU=s.AddressV=s.AddressW=D3D11_TEXTURE_ADDRESS_CLAMP;
        s.ComparisonFunc=D3D11_COMPARISON_NEVER;
        s.MaxAnisotropy=1;
        CHECK(dev->CreateSamplerState(&s,&sampler));
        D3D11_BUFFER_DESC cb={};
        cb.ByteWidth=16; cb.BindFlags=D3D11_BIND_CONSTANT_BUFFER;
        CHECK(dev->CreateBuffer(&cb,nullptr,&constants));
        ctx->CSSetShader(shader.Get(),nullptr,0);
        ctx->CSSetSamplers(0,1,sampler.GetAddressOf());
        ctx->CSSetConstantBuffers(0,1,constants.GetAddressOf());
        return S_OK;
    }
    HRESULT draw(const BYTE* src,BYTE* dst,UINT w,UINT h,UINT mode,UINT light) {
        if(!src||!dst||!w||!h||w>4096||h>256||mode>3) return E_INVALIDARG;
        if(frame.width!=w||frame.height!=h) {
            Frame next;
            next.width=w; next.height=h;
            D3D11_TEXTURE2D_DESC t={};
            t.Width=w; t.Height=h; t.ArraySize=t.MipLevels=t.SampleDesc.Count=1;
            t.Format=DXGI_FORMAT_R8G8B8A8_UNORM;
            t.BindFlags=D3D11_BIND_SHADER_RESOURCE;
            CHECK(dev->CreateTexture2D(&t,nullptr,&next.input));
            CHECK(dev->CreateShaderResourceView(next.input.Get(),nullptr,&next.srv));
            t.BindFlags=D3D11_BIND_UNORDERED_ACCESS;
            CHECK(dev->CreateTexture2D(&t,nullptr,&next.output));
            CHECK(dev->CreateUnorderedAccessView(next.output.Get(),nullptr,&next.uav));
            t.BindFlags=0; t.Usage=D3D11_USAGE_STAGING; t.CPUAccessFlags=D3D11_CPU_ACCESS_READ;
            CHECK(dev->CreateTexture2D(&t,nullptr,&next.read));
            frame=std::move(next);
        }
        UINT params[]={w,h,mode,light};
        ctx->UpdateSubresource(constants.Get(),0,nullptr,params,0,0);
        ctx->UpdateSubresource(frame.input.Get(),0,nullptr,src,w*4,0);
        ctx->CSSetShaderResources(0,1,frame.srv.GetAddressOf());
        ctx->CSSetUnorderedAccessViews(0,1,frame.uav.GetAddressOf(),nullptr);
        ctx->Dispatch((w+7)/8,(h+7)/8,1);
        ID3D11ShaderResourceView* empty=nullptr;
        ID3D11UnorderedAccessView* off=nullptr;
        ctx->CSSetShaderResources(0,1,&empty);
        ctx->CSSetUnorderedAccessViews(0,1,&off,nullptr);
        ctx->CopyResource(frame.read.Get(),frame.output.Get());
        D3D11_MAPPED_SUBRESOURCE p={};
        CHECK(ctx->Map(frame.read.Get(),0,D3D11_MAP_READ,0,&p));
        for(UINT y=0;y<h;y++) memcpy(dst+4*w*y,(BYTE*)p.pData+p.RowPitch*y,4*w);
        ctx->Unmap(frame.read.Get(),0);
        return dev->GetDeviceRemovedReason();
    }
};
extern "C" __declspec(dllexport) Lens* CreateLens(const void* code,UINT len,int warp) {
    auto lens=new(std::nothrow) Lens;
    if(lens && FAILED(lens->init(code,len,warp!=0))) {delete lens;return nullptr;}
    return lens;
}
extern "C" __declspec(dllexport) HRESULT DrawLens(Lens* lens,const BYTE* src,BYTE* dst,UINT w,UINT h,UINT mode,UINT light) {
    return lens?lens->draw(src,dst,w,h,mode,light):E_POINTER;
}
extern "C" __declspec(dllexport) void ReleaseLens(Lens* lens) {delete lens;}
extern "C" __declspec(dllexport) int HardwareLens(Lens* lens) {
    ComPtr<IDXGIDevice> dx;
    ComPtr<IDXGIAdapter> base;
    ComPtr<IDXGIAdapter1> adapter;
    DXGI_ADAPTER_DESC1 desc={};
    if(!lens||FAILED(lens->dev.As(&dx))||FAILED(dx->GetAdapter(&base))||
       FAILED(base.As(&adapter))||FAILED(adapter->GetDesc1(&desc))) return -1;
    return (desc.Flags&DXGI_ADAPTER_FLAG_SOFTWARE)?0:1;
}
