$ErrorActionPreference = 'Stop'
& .\bin\ffmpeg.exe -hide_banner -loglevel error -y -f lavfi -i 'testsrc2=size=320x180:rate=30' -f lavfi -i 'sine=frequency=440:sample_rate=48000' -f lavfi -i 'sine=frequency=880:sample_rate=48000' -map 0:v -map 1:a -map 2:a -t 25 -c:v libx264 -preset ultrafast -c:a aac -metadata:s:a:0 title=Game -metadata:s:a:1 title=Microphone 'preview-test.mp4'
if ($LASTEXITCODE -ne 0) { throw 'Unable to create preview fixture' }
& .\PlaybackTest.exe 'preview-test.mp4'
if ($LASTEXITCODE -ne 0) { throw 'Native playback test failed' }
Remove-Item 'preview-test.mp4'
