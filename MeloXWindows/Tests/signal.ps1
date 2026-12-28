# 1 s mono 440 Hz, -30 dBFS. No microphone, network or user library.
$stream = [IO.BinaryWriter]::new([IO.File]::Create((Join-Path $PWD "signal.wav")))
try {
    $stream.Write([Text.Encoding]::ASCII.GetBytes("RIFF"))
    $stream.Write([int]96036)
    $stream.Write([Text.Encoding]::ASCII.GetBytes("WAVEfmt "))
    $stream.Write([int]16)
    $stream.Write([int16]1)
    $stream.Write([int16]1)
    $stream.Write([int]48000)
    $stream.Write([int]96000)
    $stream.Write([int16]2)
    $stream.Write([int16]16)
    $stream.Write([Text.Encoding]::ASCII.GetBytes("data"))
    $stream.Write([int]96000)
    for ($i=0; $i -lt 48000; $i++) {
        $stream.Write([int16](1024 * [Math]::Sin(2*[Math]::PI*440*$i/48000)))
    }
} finally { $stream.Dispose() }
