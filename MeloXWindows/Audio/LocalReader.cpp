// Windows Media Foundation synchronous source reader. Only the PCM producer calls
// read/seek. The .NET thread pool and the producer are both MTA threads.
#define NOMINMAX
#include <windows.h>
#include <mfapi.h>
#include <mfidl.h>
#include <mfreadwrite.h>
#include <mferror.h>
#include <wrl/client.h>
#include <algorithm>
#include <cmath>
#include <memory>
#include <new>
using Microsoft::WRL::ComPtr;

#define CHECK(expr) do { HRESULT result_=(expr); if(FAILED(result_)) return result_; } while(0)
constexpr DWORD audio=MF_SOURCE_READER_FIRST_AUDIO_STREAM;
constexpr LONGLONG hz=10000000;

struct Reader {
    ComPtr<IMFSourceReader> source;
    ComPtr<IMFMediaBuffer> buffer;
    UINT32 rate=0, channels=0, bits=0;
    DWORD offset=0;
    LONGLONG skipUntil=-1;
    CO_MTA_USAGE_COOKIE mta=nullptr;
    bool started=false, eof=false, floating=false;

    ~Reader() {
        buffer.Reset();
        source.Reset();
        if(started) MFShutdown();
        if(mta) CoDecrementMTAUsage(mta);
    }

    HRESULT format() {
        ComPtr<IMFMediaType> type;
        CHECK(source->GetCurrentMediaType(audio,&type));
        GUID subtype;
        UINT32 sr,n,b,align;
        CHECK(type->GetGUID(MF_MT_SUBTYPE,&subtype));
        CHECK(type->GetUINT32(MF_MT_AUDIO_SAMPLES_PER_SECOND,&sr));
        CHECK(type->GetUINT32(MF_MT_AUDIO_NUM_CHANNELS,&n));
        CHECK(type->GetUINT32(MF_MT_AUDIO_BITS_PER_SAMPLE,&b));
        CHECK(type->GetUINT32(MF_MT_AUDIO_BLOCK_ALIGNMENT,&align));
        bool f=subtype==MFAudioFormat_Float;
        if(sr<8000 || sr>192000 || n<1 || n>2 ||
           !(f ? b==32 : subtype==MFAudioFormat_PCM && (b==16 || b==24 || b==32)) ||
           align!=n*(b/8)) return MF_E_INVALIDMEDIATYPE;
        if(rate && (rate!=sr || channels!=n || bits!=b || floating!=f)) return MF_E_INVALIDMEDIATYPE;
        rate=sr; channels=n; bits=b; floating=f;
        return S_OK;
    }

    HRESULT open(const wchar_t* path,LONGLONG* ticks) {
        CHECK(CoIncrementMTAUsage(&mta));
        CHECK(MFStartup(MF_VERSION,MFSTARTUP_NOSOCKET));
        started=true;
        ComPtr<IMFByteStream> file;
        CHECK(MFCreateFile(MF_ACCESSMODE_READ,MF_OPENMODE_FAIL_IF_NOT_EXIST,MF_FILEFLAGS_NONE,path,&file));
        CHECK(MFCreateSourceReaderFromByteStream(file.Get(),nullptr,&source));
        CHECK(source->SetStreamSelection(MF_SOURCE_READER_ALL_STREAMS,FALSE));
        CHECK(source->SetStreamSelection(audio,TRUE));
        ComPtr<IMFMediaType> requested;
        CHECK(MFCreateMediaType(&requested));
        CHECK(requested->SetGUID(MF_MT_MAJOR_TYPE,MFMediaType_Audio));
        CHECK(requested->SetGUID(MF_MT_SUBTYPE,MFAudioFormat_Float));
        if(FAILED(source->SetCurrentMediaType(audio,nullptr,requested.Get()))) {
            CHECK(requested->SetGUID(MF_MT_SUBTYPE,MFAudioFormat_PCM));
            CHECK(source->SetCurrentMediaType(audio,nullptr,requested.Get()));
        }
        CHECK(format());
        PROPVARIANT duration={};
        CHECK(source->GetPresentationAttribute(MF_SOURCE_READER_MEDIASOURCE,MF_PD_DURATION,&duration));
        *ticks=duration.vt==VT_UI8 ? duration.uhVal.QuadPart : 0;
        PropVariantClear(&duration);
        return *ticks>0 && *ticks<=hz*86400 ? S_OK : MF_E_INVALID_FILE_FORMAT;
    }

    HRESULT fill() {
        for(int attempts=0;attempts<1024 && !eof;attempts++) {
            DWORD flags=0;
            LONGLONG timestamp=0;
            ComPtr<IMFSample> sample;
            CHECK(source->ReadSample(audio,0,nullptr,&flags,&timestamp,&sample));
            if(flags&MF_SOURCE_READERF_ERROR) return E_FAIL;
            if(flags&MF_SOURCE_READERF_CURRENTMEDIATYPECHANGED) CHECK(format());
            eof=(flags&MF_SOURCE_READERF_ENDOFSTREAM)!=0;
            if(!sample) continue;
            ComPtr<IMFMediaBuffer> next;
            CHECK(sample->ConvertToContiguousBuffer(&next));
            DWORD bytes=0;
            CHECK(next->GetCurrentLength(&bytes));
            const DWORD stride=channels*(bits/8);
            if(bytes%stride || bytes>16*1024*1024) return MF_E_INVALID_FILE_FORMAT;
            if(!bytes) continue;
            offset=0;
            // MF can seek to an earlier compressed packet. Drop preroll in PCM frames.
            if(skipUntil>=0 && timestamp<skipUntil) {
                if(timestamp< -hz*86400) return MF_E_INVALID_FILE_FORMAT;
                auto skip=((skipUntil-timestamp)*rate+hz/2)/hz;
                if(skip>=bytes/stride) continue;
                offset=static_cast<DWORD>(skip)*stride;
            }
            skipUntil=-1;
            buffer=next;
            return S_OK;
        }
        return eof?S_FALSE:MF_E_INVALID_FILE_FORMAT;
    }
};

extern "C" __declspec(dllexport) HRESULT mx_open_file(const wchar_t* path,Reader** result,
    UINT32* rate,UINT32* channels,UINT32* bits,LONGLONG* duration) {
    std::unique_ptr<Reader> reader(new(std::nothrow) Reader);
    if(!reader) return E_OUTOFMEMORY;
    CHECK(reader->open(path,duration));
    *rate=reader->rate; *channels=reader->channels; *bits=reader->bits;
    *result=reader.release();
    return S_OK;
}
extern "C" __declspec(dllexport) void mx_close_file(Reader* reader) { delete reader; }

extern "C" __declspec(dllexport) HRESULT mx_seek_file(Reader* r,LONGLONG ticks) {
    PROPVARIANT pos={};
    pos.vt=VT_I8;
    pos.hVal.QuadPart=ticks;
    CHECK(r->source->SetCurrentPosition(GUID_NULL,pos));
    r->buffer.Reset();
    r->skipUntil=ticks;
    r->eof=false;
    return S_OK;
}
extern "C" __declspec(dllexport) HRESULT mx_read_file(Reader* r,float* dst,int frames,int* read) {
    *read=0;
    const DWORD step=r->bits/8, stride=r->channels*step;
    while(*read<frames) {
        if(!r->buffer) {
            HRESULT hr=r->fill();
            if(hr!=S_OK) return hr;
        }
        DWORD size=0;
        BYTE* data=nullptr;
        CHECK(r->buffer->Lock(&data,nullptr,&size));
        if(size<=r->offset || size%stride) {
            r->buffer->Unlock();
            return MF_E_INVALID_FILE_FORMAT;
        }
        DWORD n=std::min<DWORD>(frames-*read,(size-r->offset)/stride);
        const BYTE* p=data+r->offset;
        for(DWORD i=0;i<n*r->channels;i++,p+=step) {
            float x;
            if(r->floating) memcpy(&x,p,4);
            else {
                // Left-justify signed little-endian PCM without unaligned reads.
                INT32 q=0;
                memcpy(reinterpret_cast<BYTE*>(&q)+4-step,p,step);
                x=q/2147483648.f;
            }
            *dst++=std::isfinite(x)?x:0.f;
        }
        CHECK(r->buffer->Unlock());
        *read+=n;
        r->offset+=n*stride;
        if(r->offset==size) r->buffer.Reset();
    }
    return S_OK;
}
