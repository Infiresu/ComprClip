# ComprClip

Приложение Windows x64 для сжатия игровых клипов с использованием NVIDIA NVENC и FFmpeg.

## Установка

Скачайте `ComprClip-Setup.exe` со [страницы релизов](https://github.com/Infiresu/ComprClip/releases). Установщик включает FFmpeg, FFprobe, FFplay; установка системного компонента HEVC предлагается отдельно.

## Возможности

- HEVC, CQ 22, p7, минимальная экономия 15% по умолчанию.
- Пакетное сжатие, проверка кадров и аудиодорожек, сохранение исходников до явного подтверждения замены.
- Ускоренный однопроходный режим NVENC, возможность вернуть полный второй проход.
- Обновления из GitHub Releases с проверкой SHA-256 и подтверждением установки.

[Инструкция](README.txt) · [Сборка](BUILD.txt)

## Сторонние компоненты

- FFmpeg 8.0.1 Essentials от Gyan: [релиз, исходный код и лицензии](https://github.com/GyanD/codexffmpeg/releases/tag/8.0.1). Лицензия сборки включена в папку bin установщика.
- Inter: [SIL Open Font License](fonts/OFL.txt).
- Microsoft HEVC Video Extensions: системный компонент Microsoft. Установка и лицензирование выполняются Windows.
