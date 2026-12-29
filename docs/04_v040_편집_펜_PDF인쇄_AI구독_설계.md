# 11. 또또PDF리더 (DdoddoPDF) v0.4.0 확장 설계서
- 작성 일시: 2026-12-29 23:42
- 전제: 현재 대기 중인 `v0.3.0` (`TODO_CLAUDE.md`: 두 쪽 보기 F20·문서 정보 F22·쪽 PNG/영역 캡처 F23·책갈피) 완료 직후 착수할 차기 버전 명세

---

## 1. Word 및 타 프로그램 인쇄 → PDF로 인쇄 기능
### 기술 제약과 현실적 2중 아키텍처
- **제약**: Windows 11에서 코드 서명 없는 자체 커널/포트모니터 프린터 드라이버를 배포하면 SmartScreen·Print Spooler 격리·관리자 권한 이슈로 설치 실패율이 높다.
- **해법 A (Windows 기본 `Microsoft Print to PDF` 연동 + 원클릭 "PDF 인쇄 받기 폴더")**:
  - Windows 내장 MS 서명 드라이버(`Microsoft Print to PDF`)를 활용하거나, 선택적 관리자 스크립트로 `DdoddoPDF로 인쇄` 프린터(MS Print to PDF 드라이버 재사용)를 등록할 수 있게 안내·지원.
  - 전용 인쇄 받기 폴더(`%USERPROFILE%\Documents\DdoddoPDF_Print\`)를 `FileSystemWatcher`로 감시해 Word/한글/브라우저에서 해당 위치로 PDF 인쇄 시 **또또PDF리더 새 탭으로 즉시 자동 열기**.
- **해법 B (Word `.docx`/`.doc`·이미지 직접 열기 → 내부 PDF 변환)**:
  - 사용자가 Word 문서를 또또PDF리더에 드래그하거나 `[파일 → Word를 PDF로 열기]` 선택 시, 설치된 MS Word COM(`ExportAsFixedFormat`) 또는 LibreOffice(`--headless --convert-to pdf`)를 호출해 PDF로 인쇄 변환한 뒤 즉시 탭에 연다(Office 미설치 시 안내).

## 2. PDF 문구 수정 기능 (화이트아웃 덮어쓰기 + 글 덧쓰기 F27)
- **엔진 선택**: `PDFsharp 6.2.4` (MIT 라이선스 마지막 버전, `9. DdoddoConvert`에서 이미 검증 — 6.5 이상 업그레이드 금지!).
- **구현 방식**:
  - **문구 수정 도구**: 사용자가 PDF 위의 기존 문구 영역을 드래그 지정 → 배경색(자동 추출 또는 흰색)으로 덮어쓰기(화이트아웃) → Windows 시스템 한글 폰트(맑은 고딕 등 TTF 임베딩)로 새 문구·크기·색상 입력.
  - **글 덧쓰기(F27)**: 문서 빈 공간·양식 칸을 클릭해 텍스트 박스 직접 추가.
  - **원본 보호 + 실제 PDF 저장**: 편집 중에는 사이드카 JSON(`FormatVersion = 2`)으로 즉시 미리보기하고, `[PDF로 저장 / 다른 이름으로 저장]` 시 `PDFsharp 6.2.4`로 수정·덧쓰기 내용을 실제 PDF 페이지에 구워(Flatten) 저장.

## 3. 손글씨(펜) 기능
- **데이터 모델**: `PdfAnnotationStore.cs`의 정규화 좌표(0.0-1.0) 구조를 `FormatVersion = 2`로 확장해 `InkStroke(Color, Thickness, Opacity, List<NormPoint> Points)` 저장(회전·배율 독립, 기존 `v1` JSON 100% 하위 호환).
- **드로잉 UX**: `PagesView.Annotations.cs`에서 펜 모드·형광펜 모드·지우개(획 단위 삭제)·색상 5종·굵기 1-16px·`Ctrl+Z`/`Ctrl+Y` 실행 취소 지원(마우스·터치·펜 스타일러스 입력 대응).
- **PDF 굽기 내보내기**: `[주석/손글씨 포함 PDF 저장]` 시 `PDFsharp 6.2.4` `XGraphics.DrawLines`로 벡터 경로를 PDF에 영구 기록.

## 4. 메모리 점유 최적화 (v0.4.0 동시 적용)
- 창 최소화(`WindowState.Minimized`) 또는 60초 유휴 시 `PagesView` 렌더 캐시(`192MB` → 활성 화면 외 페이지 우선 축소) 및 `PixelBufferPool`(`96MB`)·`ThumbnailList`(`200쪽`)를 자동 트림.
- 비활성 탭의 오래된 렌더 캐시는 우선 방출하고, 다중 탭 전환 시에도 메모리 급증을 억제.

## 5. AI 기반 문서 요약 + 구독 모델 (선택 확장 Phase)
- **원칙**: 기본 뷰어·편집·펜·PDF 인쇄 기능은 **영구 무료**로 신뢰·유입 확보.
- **AI 요약 기능(Pro)**:
  - PDFium으로 로컬 텍스트 추출 → 페이지별 청킹 → 1페이지 핵심 요약 / 목차별 요약 / Q&A 질의응답 / 계약서 주의조항 추출.
  - **수익 모델(하이브리드 추천)**:
    1. **월 구독(Pro, 예: 월 3,900원 / 연 39,000원)**: 별도 API 키 설정 없이 바로 쓰는 Gemini Flash 기반 월 요약 크레딧 제공(결제는 Paddle / Lemon Squeezy / Toss 등 MoR 권장).
    2. **BYOK(내 API 키 사용) 무료/일회성 옵션**: 개발자·파워유저가 본인 Gemini API 키를 넣으면 무료로 AI 요약 사용 가능.
