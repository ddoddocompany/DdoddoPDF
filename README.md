<p align="center">
  <img src="src/DdoddoPDF.App/Assets/app-source.png" width="112" alt="또또PDF리더 아이콘">
</p>

<h1 align="center">또또PDF리더 (DdoddoPDF)</h1>

<p align="center">가볍고 빠른 Windows용 PDF 뷰어예요.</p>

<p align="center">광고도, 계정도, 로그인도 없어요. PDF뿐 아니라 마크다운(.md, .markdown) 문서도 같은 창에서 열어 볼 수 있어요.</p>

<p align="center">
  <a href="../../releases/latest"><b>설치 파일 내려받기</b></a> ·
  Windows 10/11 64비트 · 무료 · MIT 라이선스
</p>

<p align="center"><a href="#english">English</a></p>

<p align="center">
  <img src="docs/screenshot.png" width="860" alt="또또PDF리더 어두운 화면: 왼쪽 목차, 오른쪽 PDF 본문">
</p>

---

## 특징

### PDF 보기

- **여러 가지 열기 방법.** `열기` 버튼, `Ctrl+O`, 창에 끌어다 놓기, 파일 더블클릭(설치할 때 연결을 고른 경우)으로 열어요. 암호가 걸린 PDF도 열 수 있어요.
- **보기 조절.** 연속 스크롤, 확대·축소, 너비 맞춤, 쪽 맞춤, 90도 회전을 지원해요. 회전은 보기만 바뀌고 원본 파일은 그대로예요.
- **미리보기와 목차.** 왼쪽 패널에서 쪽 미리보기와 목차를 봐요. 패널은 끌어서 넓힐 수 있고, 긴 제목은 줄을 바꿔 보여 줘요. (v0.2.1)
- **찾기와 복사.** 문서 안에서 찾고, 글자를 끌어서 골라 복사해요.
- **링크.** 문서 안 링크는 해당 쪽으로 이동하고, 웹 주소는 한 번 물어본 뒤 열어요.
- **형광펜과 메모.** 글자를 고른 뒤 마우스 오른쪽 버튼이나 `Ctrl+H`로 칠해요. 노랑, 초록, 분홍 중에서 고르고 짧은 메모도 붙일 수 있어요. 메모가 있는 곳에 마우스를 올리면 메모가 보이고, 오른쪽 버튼으로 메모를 고치거나 형광펜을 지울 수 있어요. 다시 열면 그대로 불러와요. (v0.2.0)
- **인쇄.** 전체, 현재 쪽, 쪽 범위를 골라 인쇄해요.
- **전체 화면과 발표 모드.** 발표 모드에서는 한 쪽씩 화면에 꽉 차게 보여 줘요.

### 펜과 편집 (v0.4.0)

- **손글씨.** `펜·편집` 버튼이나 `Ctrl+E`를 누르고 마우스·펜·터치로 써요. 펜, 형광펜, 지우개, 색 5가지, 굵기 1-16px, 실행 취소(`Ctrl+Z`)와 다시 실행(`Ctrl+Y`)이 있어요.
- **문구 고치기와 글 넣기.** 고칠 글자를 끌어서 고르면 그 자리를 덮고 새 글을 써요. 빈 곳에는 글을 더할 수 있어요. 원래 글자는 보이지 않게 덮을 뿐 파일 안에 남으니, 개인 정보를 지우는 용도로는 쓰지 마세요.
- **편집 포함 PDF 저장.** `Ctrl+S`로 편집 내용을 넣은 PDF를 만들어요. 다른 이름으로 저장하는 것이 기본이고, 원본을 덮어쓸 때는 한 번 더 물어요. 암호나 편집 제한이 걸린 PDF는 저장할 수 없어요.

### Word 문서와 인쇄 받기 (v0.4.0)

- **Word 문서 열기.** `.docx`, `.doc`, `.rtf`를 PDF로 바꿔 열어요. 컴퓨터에 Microsoft Word나 LibreOffice가 있어야 해요. 원본 Word 파일은 고치지 않아요.
- **인쇄해서 받기.** 설정에서 `PDF 인쇄 받기`를 켜고, 다른 프로그램에서 `Microsoft Print to PDF`로 인쇄해 정해 둔 폴더(처음 값은 `문서\DdoddoPDF_Print`)에 저장하면 새 탭으로 열려요. 또또PDF리더가 켜져 있을 때만 동작해요.

### 마크다운 보기

- **문서 모양 그대로.** 제목, 문단, **굵게**, *기울임*, ~~취소선~~, `코드`, 목록(번호 있는 것, 없는 것, 할 일 목록), 인용, 가로선, 코드 블록, 표를 보여 줘요.
- **웹 링크.** 웹 주소(`http`, `https`, `mailto`)는 열기 전에 한 번 물어보고 열어요. `file:` 같은 주소는 열지 않아요.
- **문서 링크.** `docs/guide.md`, `./notes.md`, `../README.md`처럼 상대 경로로 적은 `.md` 링크를 누르면 새 탭에서 열려요. 컴퓨터 전체 경로나 네트워크 경로로 적은 링크, 없는 파일은 열지 않아요. (v0.2.0)
- **그림.** 문서 위치를 기준으로 상대 경로로 적은 그림(png, jpg, gif, bmp 등)을 보여 줘요. 웹 주소나 컴퓨터 전체 경로로 적은 그림, 파일이 없는 그림은 설명 글자만 보여 줘요.
- **한글 인코딩.** 한글 파일이 깨지지 않아요. UTF-8(BOM이 있든 없든)을 먼저 읽고, 아니면 윈도우 기본 인코딩으로 다시 읽어요.
- **화면 색.** 창 색(밝게·어둡게)에 맞춰 문서 색도 바뀌어요.
- **찾기 전체 강조.** `Ctrl+F`로 찾으면 일치하는 곳이 모두 노랗게 표시되고, 지금 보고 있는 곳은 주황색이에요. (v0.2.0)
- **확대와 복사.** `Ctrl+휠`로 글자를 확대·축소하고, 글자를 끌어서 `Ctrl+C`로 복사해요.

### 함께 쓰기

- **탭.** PDF와 마크다운을 탭으로 나란히 열고 `Ctrl+Tab`으로 오갈 수 있어요. 같은 파일을 또 열면 이미 열린 탭으로 이동해요.
- **최근 파일.** 파일을 열지 않았을 때는 최근에 연 파일 목록이 나와요. PDF는 마지막으로 본 쪽도 기억해요.
- **설정.** 시작할 때 마지막 문서 다시 열기, 기본 확대, 화면 색(윈도우 설정 따르기·밝게·어둡게)을 고를 수 있어요.
- **읽기 편한 화면.** 높은 해상도 모니터에서도 잘 읽히게 글자와 단추를 키웠고, 어두운 화면에서 글자가 묻히지 않게 색을 다듬었어요. (v0.2.1)

## 사용법

1. `열기` 버튼이나 `Ctrl+O`로 파일을 골라요. 창에 끌어다 놓아도 돼요.
2. 왼쪽 패널(`F4`)의 쪽 미리보기와 목차로 PDF 안을 옮겨 다녀요.
3. `Ctrl+F`로 내용을 찾고, PDF에서는 글자를 고른 뒤 `Ctrl+H`로 형광펜을 칠해요.
4. 파일을 더 열면 탭으로 늘어나요. `Ctrl+Tab`으로 오가요.

## 지원 형식

| 형식 | 확장자 | 보기 | 찾기·복사 | 인쇄 | 형광펜·메모 |
|---|---|:---:|:---:|:---:|:---:|
| PDF | `.pdf` | ✓ | ✓ | ✓ | ✓ |
| 마크다운 | `.md`, `.markdown` | ✓ | ✓ | | |

## 단축키

| 키 | 동작 |
|---|---|
| `Ctrl+O` | 파일 열기 |
| `Ctrl+W` | 현재 탭 닫기 |
| `Ctrl+Tab` / `Ctrl+Shift+Tab` | 다음 탭 / 이전 탭 |
| `Ctrl+P` | 인쇄(PDF) |
| `Ctrl+F` | 찾기 (`F3` 다음, `Shift+F3` 이전, `Esc` 닫기) |
| `Ctrl+C` | 고른 글자 복사 |
| `Ctrl+H` | 고른 글자에 형광펜 칠하기(PDF) |
| `Ctrl+E` | 펜·편집 도구 열고 닫기(PDF) |
| `Ctrl+Z` / `Ctrl+Y` | 실행 취소 / 다시 실행(PDF 편집) |
| `Ctrl+S` | 편집 포함 PDF 저장 |
| `Ctrl+휠`, `Ctrl++`, `Ctrl+-` | 확대 / 축소 |
| `Ctrl+0` | 너비 맞춤(PDF), 100%(마크다운) |
| `PageUp` / `PageDown`, `Home` / `End` | 쪽 이동(PDF), 위아래 이동(마크다운) |
| `Ctrl+G` | 쪽 번호로 이동(PDF) |
| `Ctrl+R` / `Ctrl+Shift+R` | 오른쪽 / 왼쪽으로 회전(PDF) |
| `F4` | 미리보기·목차 패널 열고 닫기(PDF) |
| `F5` | 발표 모드(PDF) |
| `F11` | 전체 화면 |
| `F1` | 도움말 |

## 알아 둘 점

- 마크다운은 보기 전용이고 인쇄는 아직 지원하지 않아요.
- 마크다운 안의 HTML 태그는 화면에 나타나지 않고, `<br>`와 `<img>`만 읽어요.
- PDF 파일은 `편집 포함 PDF 저장`을 할 때만 새로 써요. 형광펜, 메모, 손글씨, 문구 편집은 저장하기 전까지 내 컴퓨터(`%LOCALAPPDATA%\DdoddoPDF\annotations`)에 따로 있어요. 그래서 다른 프로그램에서 같은 PDF를 열면 보이지 않고, 파일 위치를 옮기면 다시 불러오지 못해요.
- 원본을 덮어쓰면 손글씨와 문구 편집만 파일에 들어가고, 형광펜과 메모는 계속 고칠 수 있게 따로 남아요. 다른 이름으로 저장하면 형광펜까지 파일에 넣어요. 메모 글은 파일에 넣지 않아요.
- 마크다운에서 일치하는 곳이 아주 많으면(2,000곳 넘음) 앞쪽 2,000곳만 노랗게 칠하고, 찾은 개수는 전체로 보여 줘요.

## 설치

[Releases](../../releases/latest)에서 `DdoddoPDF-<버전>-setup.exe`를 받아 실행해요.

- 관리자 권한 없이 내 계정 폴더에 설치돼요.
- .NET 런타임이 들어 있어서 따로 설치할 것이 없어요.
- 아직 코드 서명 인증서가 없어서, 처음 실행할 때 "Windows의 PC 보호" 창이 뜰 수 있어요. **추가 정보 → 실행**을 눌러 주세요. 소스 코드가 공개돼 있어 어떤 프로그램인지 직접 확인할 수도 있어요.
- 설치할 때 `.pdf`, `.md`(`.markdown`) 파일을 이 프로그램으로 열지 고를 수 있어요. 둘 다 처음에는 꺼져 있어요.
- 설치 없이 쓰려면 `DdoddoPDF-<버전>-win-x64.zip`을 받아 압축을 풀고 `DdoddoPDF.exe`를 실행해요.
- 윈도우 10(2004 이상) 또는 윈도우 11, 64비트가 필요해요.

## 빌드

필요: Windows 10/11 x64, .NET 10 SDK

PDFium DLL은 저장소에 없어서, 처음 한 번은 받아 와야 해요.

```powershell
powershell -ExecutionPolicy Bypass -File tools\fetch-pdfium.ps1
dotnet build
dotnet test
```

빌드 결과물은 `%LOCALAPPDATA%\DdoddoPDF.build`에 생겨요.

소개 화면(`docs/screenshot.png`)을 다시 찍으려면 (Python 3 필요):

```powershell
python tools\make-sample-pdf.py $env:TEMP\sample.pdf
dotnet run --project src\DdoddoPDF.App -- --capture-screenshot docs\screenshot.png $env:TEMP\sample.pdf
```

설치 파일과 ZIP까지 만들려면 (Inno Setup 6 필요):

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1 -Test -Package
```

## 구조

| 폴더 | 내용 |
|---|---|
| `src/DdoddoPDF.Core` | PDFium 연결, 마크다운 해석, 형광펜·설정·최근 파일 저장 등 핵심 기능 |
| `src/DdoddoPDF.App` | 화면 (WPF) |
| `tests/DdoddoPDF.Tests` | 자동 테스트 |
| `installer` | 설치 파일 스크립트 (Inno Setup) |
| `tools` | PDFium 받기, 아이콘 만들기, 예시 문서 만들기 스크립트 |
| `third_party/pdfium` | PDFium 버전 정보와 라이선스 |
| `docs` | 기획서, 기술 설계서, 화면 설계서, 개발 준비 문서, 소개 화면 |

## 라이선스

- 또또PDF리더 코드: MIT ([LICENSE.txt](LICENSE.txt))
- PDF 그리기: [PDFium](https://pdfium.googlesource.com/pdfium/) (BSD 3-Clause 등)
- 편집 내용 저장: [PDFsharp](https://github.com/empira/PDFsharp) 6.2.4 (MIT)
- 제3자 고지 전문은 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)에 있고, 배포 파일에도 들어 있어요.

## English

DdoddoPDF is a free, lightweight PDF viewer for Windows 10/11 (64-bit) that also opens Markdown files (`.md`, `.markdown`) in the same window. No ads, no account, no sign-in. The interface is in Korean.

- PDF: continuous scrolling, zoom, fit width or page, rotation, thumbnails and outline, text search and copy, password-protected files, printing, full screen and presentation mode.
- New in v0.2.0: highlight PDF text in yellow, green or pink and attach short notes. Highlighting does not modify the original PDF; highlights are stored separately on your PC (`%LOCALAPPDATA%\DdoddoPDF\annotations`).
- New in v0.4.0: pen, highlighter and eraser, cover-and-retype text edits, saving a PDF with those edits, opening Word documents (needs Microsoft Word or LibreOffice), and auto-opening PDFs printed into a watched folder. A file is rewritten only when you save edits. Covering text is not redaction: the original text stays in the file.
- New in v0.2.0: Markdown search highlights every match, and relative `.md` links open in a new tab.
- Markdown is view-only and cannot be printed yet.
- New in v0.2.1: larger text and controls, a wider outline panel that wraps long titles, and readable dark mode.
- Tabs for multiple documents, recent files, and light or dark colors.

Download the installer from [Releases](../../releases/latest).
