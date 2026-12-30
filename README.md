<p align="center">
  <img src="src/DdoddoPDF.App/Assets/app-source.png" width="112" alt="또또PDF리더 아이콘">
</p>

<h1 align="center">또또PDF리더 (DdoddoPDF)</h1>

<p align="center">가볍고 빠른 Windows용 PDF 뷰어예요.</p>

<p align="center">광고도, 계정도, 로그인도 없어요. 원하면 AI 요약을 켜서 긴 문서를 정리할 수 있고, PDF뿐 아니라 마크다운(.md, .markdown) 문서도 같은 창에서 열어 볼 수 있어요.</p>

<p align="center">
  <a href="../../releases/latest"><b>설치 파일 내려받기</b></a> ·
  Windows 10/11 64비트 · 보기와 편집은 영구 무료 · MIT 라이선스
</p>

<p align="center"><a href="#english">English</a></p>

<p align="center">
  <img src="docs/screenshot.png" width="860" alt="또또PDF리더 어두운 화면: 왼쪽 목차, 오른쪽 PDF 본문">
</p>

---

## 특징

### AI 요약 (v1.0.0)

도구 모음의 `AI 요약` 버튼이나 `Ctrl+Shift+A`로 오른쪽 패널을 열어요.

- **핵심 요약.** 세 줄 결론과 핵심 요점을 정리해요.
- **계약서 점검.** 살펴볼 조항과 빠진 조항을 위험도(높음, 보통, 참고)와 함께 알려 줘요. 참고용이며 법률 자문이 아니에요.
- **문서 Q&A.** 열린 문서 내용을 근거로 질문에 답해요.
- **근거 확인.** 결과의 `p.N`을 누르면 그 쪽으로 가서 인용한 문구를 잠깐 표시해요. `형광펜`을 누르면 형광펜으로 남겨요.
- **범위 고르기.** 전체 쪽, 현재 쪽 주변(앞뒤 10쪽), 직접 입력 중에서 골라요. 300쪽이나 35만 자를 넘으면 범위를 좁혀 달라고 안내해요.
- 글자가 없는 그림(스캔) PDF는 요약할 수 없고, 이때는 아무것도 보내지 않아요.
- AI가 만든 결과는 틀릴 수 있어요. 중요한 내용은 원문에서 확인하세요.

### 요금 구성

| 구성 | 값 | 쓸 수 있는 것 |
|---|---|---|
| 무료 | 0원 (영구) | 보기, 찾기, 인쇄, Word 열기, 펜·편집, 형광펜 등 AI 요약을 뺀 모든 기능 |
| Pro 구독 (준비 중) | 연 39,000원(추천) 또는 월 4,900원 | API 키 없이 AI 요약. 월 300회, PC 3대 |
| 내 키(BYOK) | 앱 값 0원, Google 사용료는 내 계정 기준 | 내 Gemini API 키로 AI 요약 |

- 설정·플랜 창(패널 아래 `설정·플랜` 또는 `도구 ▾` 메뉴)에서 골라요.
- 내 Gemini API 키는 [Google AI Studio](https://aistudio.google.com/apikey)에서 만들어요. 키는 이 PC에 윈도우 계정으로 암호화해 저장하고(`%LOCALAPPDATA%\DdoddoPDF\secrets.dat`), 언제든 지울 수 있어요. 기본 모델은 `gemini-3.8-flash`이고 바꿀 수 있어요.
- Pro 구독은 서버와 결제 페이지를 여는 대로 쓸 수 있어요. 결제는 Paddle이 처리하고, 결제 뒤 받은 라이선스 키를 넣어 활성화해요.

### 문서 글자가 나가는 때

`요약 시작`(`점검 시작`, `질문 보내기`)을 누를 때만, 고른 범위의 글자를 보내요. 파일 자체는 보내지 않아요.

- **내 키:** 이 PC에서 Google Gemini로 바로 보내요. 무료 등급 키는 Google 약관에 따라 보낸 내용이 서비스 개선에 쓰일 수 있어요.
- **Pro:** 또또PDF리더 서버를 거쳐 Google Gemini로 보내요. 서버에는 문서 글자를 저장하지 않아요. 활성화할 때는 PC 이름이 함께 전달돼요.
- `문구 고치기`로 덮은 원래 글자도 파일 안에 남아 있어서 함께 보내질 수 있어요. 민감한 문서는 보내기 전에 확인하세요.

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
5. AI 요약을 쓰려면 `Ctrl+Shift+A`로 패널을 열고, `설정·플랜`에서 내 키를 넣은 뒤 `요약 시작`을 눌러요.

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
| `Ctrl+Shift+A` | AI 요약 패널 열고 닫기(PDF). 패널 안에서 `Esc`는 요청 취소, 요청이 없으면 닫기 |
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

- 마크다운은 보기 전용이고 인쇄는 아직 지원하지 않아요. AI 요약은 PDF에서만 써요.
- AI 요약 결과는 파일에 저장하지 않아요. 탭을 닫으면 사라지니 필요하면 `결과 복사`를 쓰세요.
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
| `src/DdoddoPDF.Core` | PDFium 연결, 마크다운 해석, 형광펜·설정·최근 파일 저장, AI 요청 등 핵심 기능 |
| `src/DdoddoPDF.App` | 화면 (WPF) |
| `tests/DdoddoPDF.Tests`, `tests/DdoddoPDF.App.Tests` | 자동 테스트 |
| `server` | Pro 구독용 서버(라이선스, 횟수, 요약 중계) |
| `installer` | 설치 파일 스크립트 (Inno Setup) |
| `tools` | PDFium 받기, 아이콘 만들기, 예시 문서 만들기 스크립트 |
| `third_party/pdfium` | PDFium 버전 정보와 라이선스 |
| `docs` | 기획서, 기술 설계서, 화면 설계서, 개발 준비 문서, AI 요약·요금 구성 설계, 소개 화면 |

## 라이선스

- 또또PDF리더 코드: MIT ([LICENSE.txt](LICENSE.txt))
- PDF 그리기: [PDFium](https://pdfium.googlesource.com/pdfium/) (BSD 3-Clause 등)
- 편집 내용 저장: [PDFsharp](https://github.com/empira/PDFsharp) 6.2.4 (MIT)
- API 키 암호화: System.Security.Cryptography.ProtectedData (.NET, MIT)
- 제3자 고지 전문은 [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt)에 있고, 배포 파일에도 들어 있어요.

## English

DdoddoPDF is a lightweight PDF viewer for Windows 10/11 (64-bit) that also opens Markdown files (`.md`, `.markdown`) in the same window. Viewing and editing are free forever, with no ads, no account and no sign-in. The interface is in Korean.

- New in v1.0.0: an AI side panel (`Ctrl+Shift+A`) with key-point summary, contract check and document Q&A, page-number citations that jump to and highlight the quoted text. Use your own Gemini API key (stored encrypted on your PC), or the Pro subscription (39,000 KRW a year or 4,900 KRW a month, not yet open).
- The text of the selected page range is sent only when you start a request: to Google Gemini with your own key, or through the DdoddoPDF server with Pro. Scanned (image-only) PDFs cannot be summarized. AI output can be wrong and is not legal advice.
- PDF: continuous scrolling, zoom, fit width or page, rotation, thumbnails and outline, text search and copy, password-protected files, printing, full screen and presentation mode.
- New in v0.2.0: highlight PDF text in yellow, green or pink and attach short notes. Highlighting does not modify the original PDF; highlights are stored separately on your PC (`%LOCALAPPDATA%\DdoddoPDF\annotations`).
- New in v0.4.0: pen, highlighter and eraser, cover-and-retype text edits, saving a PDF with those edits, opening Word documents (needs Microsoft Word or LibreOffice), and auto-opening PDFs printed into a watched folder. A file is rewritten only when you save edits. Covering text is not redaction: the original text stays in the file.
- New in v0.2.0: Markdown search highlights every match, and relative `.md` links open in a new tab.
- Markdown is view-only and cannot be printed yet.
- New in v0.2.1: larger text and controls, a wider outline panel that wraps long titles, and readable dark mode.
- Tabs for multiple documents, recent files, and light or dark colors.

Download the installer from [Releases](../../releases/latest).
