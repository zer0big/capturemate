# CaptureMate

간단하게 찍고, 바로 쓰는 Windows 화면 캡처 도구다. ALCapture·PicPick처럼 "캡처 → 주석 → 복사/저장"을 한 흐름으로 끝내되, 필요한 기능만 담아 가볍게 유지한다.

## 주요 기능

| 구분 | 내용 |
|---|---|
| 캡처 | 영역(창 자동 감지·돋보기), 전체 화면, 활성 창, 스크롤 캡처, 지연 캡처, 커서 포함 |
| 부가 도구 | 화면 고정(항상 위), 색상 추출(HEX 복사), 텍스트 추출(OCR) |
| 편집기 | 펜, 선, 화살표, 사각형, 원, 형광펜, 텍스트, 번호, 모자이크, 자르기, 선택/이동, 실행 취소·다시 실행 |
| 번호 도구 | 숫자·대문자·소문자·로마자·한글 형식, 채운 원/둥근 사각/테두리 원 모양, 중간 수정·재정렬 |
| 설정 | 단축키 변경, 저장 폴더·형식(PNG/JPG), 자동 복사·저장, Windows 시작 시 자동 실행 |

## 다운로드

[Releases](https://github.com/zer0big/capturemate/releases)에서 `CaptureMate-win-x64.zip`을 받아 압축을 풀고 `CaptureMate.exe`를 실행한다. .NET 설치는 필요 없다(Windows 10 1903 이상, 64비트).

코드 서명이 없어 처음 실행 시 SmartScreen 경고가 나올 수 있다. "추가 정보 → 실행"을 선택한다.

## 기본 단축키

| 기능 | 단축키 |
|---|---|
| 영역 캡처 | `PrintScreen` |
| 전체 화면 | `Ctrl+PrintScreen` |
| 활성 창 | `Alt+PrintScreen` |
| 스크롤 캡처 | `Shift+PrintScreen` |
| 화면 고정 | `Ctrl+Shift+PrintScreen` |
| 색상 추출 | `Ctrl+Alt+PrintScreen` |
| 텍스트 추출(OCR) | `Ctrl+Alt+T` |

모든 단축키는 설정 창에서 바꿀 수 있다. `PrintScreen`이 반응하지 않으면 Windows 설정 → 접근성 → 키보드의 "Print screen 버튼으로 화면 캡처 열기"를 끈다.

## 빌드

.NET 8 SDK가 필요하다.

```
dotnet build -c Release
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

`v1.0.0` 같은 태그를 푸시하면 GitHub Actions가 단일 exe를 빌드해 Releases에 올린다.

## 저장소 구조

```
Assets/      로고·아이콘
Services/    캡처, 설정, 단축키, OCR, 스크롤 캡처
Views/       메인 창, 편집기, 설정, 선택 오버레이, 고정 창
tools/       아이콘 생성·UI 로드 점검 스크립트
docs/        사용자 가이드, 배포·공유 가이드
```

## 추가 문서

- [사용자 가이드](docs/user-guide.md)
- [배포 및 공유 가이드](docs/sharing-guide.md)

## 알려진 사항

- 스크롤 캡처는 대상 창에 마우스 휠을 보내는 방식이라, 휠 스크롤을 받지 않는 화면에서는 동작하지 않는다.
- OCR은 Windows에 설치된 언어 팩을 사용한다. 한국어 인식은 한국어 언어 팩이 필요하다.
