using System.Windows;
using System.Windows.Controls;

namespace DdoddoPDF.App;

/// <summary>단축키 안내. 단축키를 더하거나 바꾸면 여기도 고친다.</summary>
public partial class HelpWindow : Window
{
    private static readonly (string Group, (string Keys, string Text)[] Rows)[] Shortcuts =
    [
        ("파일",
        [
            ("Ctrl+O", "파일 열기"),
            ("Ctrl+P", "인쇄 (전체·현재 쪽·범위)"),
            ("Ctrl+W", "현재 탭 닫기"),
            ("Ctrl+Tab", "다음 탭"),
            ("Ctrl+Shift+Tab", "이전 탭"),
            ("끌어다 놓기", "창에 PDF, 마크다운(.md), Word(.docx, .doc, .rtf) 파일을 놓으면 열려요"),
        ]),
        ("펜과 편집 (PDF)",
        [
            ("Ctrl+E", "펜·편집 도구 막대 열고 닫기"),
            ("펜, 형광펜, 지우개", "마우스·펜·터치로 끌어서 쓰기. 지우개는 선 하나씩 지워요"),
            ("문구 고치기", "고칠 글자를 끌어서 고르면 그 자리를 덮고 새 글을 써요"),
            ("글 넣기", "빈 곳을 눌러 글 더하기"),
            ("Ctrl+Z / Ctrl+Y", "실행 취소 / 다시 실행"),
            ("Ctrl+S", "편집 포함 PDF 저장 (다른 이름으로 저장할 수 있어요)"),
            ("Esc", "고른 도구 내려놓기"),
        ]),
        ("Word 문서와 인쇄 받기",
        [
            ("도구 ▾", "Word 문서를 PDF 로 열기 (Microsoft Word 나 LibreOffice 필요)"),
            ("도구 ▾", "PDF 인쇄 받기를 켜면 정해 둔 폴더에 인쇄한 PDF 가 새 탭으로 열려요"),
        ]),
        ("마크다운 문서 (.md, .markdown)",
        [
            ("Ctrl+O", "PDF 와 함께 마크다운 파일도 열 수 있어요. 탭으로 나란히 열려요"),
            ("Ctrl+F", "문서 안에서 찾기 (F3 다음, Shift+F3 이전)"),
            ("Ctrl+휠, Ctrl++ / Ctrl+-", "글자 확대 / 축소 (Ctrl+0 은 100%)"),
            ("글자 위에서 끌기, Ctrl+C", "글자 고르기와 복사"),
            ("링크 클릭", "웹 주소(http, https, mailto)는 확인 후 열리고, 상대 경로로 적은 .md 문서는 새 탭으로 열려요"),
            ("PageUp / PageDown, Home / End", "위아래로 이동"),
        ]),
        ("찾기와 복사",
        [
            ("Ctrl+F", "찾기"),
            ("F3, Enter", "다음 결과"),
            ("Shift+F3", "이전 결과"),
            ("Esc", "찾기 닫기"),
            ("글자 위에서 끌기", "글자 고르기"),
            ("Ctrl+C", "고른 글자 복사"),
            ("빈 곳에서 끌기", "화면 옮기기"),
        ]),
        ("형광펜과 메모 (PDF)",
        [
            ("글자 고른 뒤 Ctrl+H", "마지막에 쓴 색(처음엔 노랑)으로 형광펜 칠하기"),
            ("오른쪽 버튼", "노랑·초록·분홍 고르기, 메모 달아 칠하기"),
            ("형광펜 위에 마우스", "메모 보기 (메모가 있는 형광펜은 아래에 가는 줄이 있어요)"),
            ("형광펜 위에서 오른쪽 버튼", "메모 고치기, 형광펜 지우기"),
        ]),
        ("쪽 이동",
        [
            ("PageUp / PageDown", "이전 쪽 / 다음 쪽"),
            ("Home / End", "첫 쪽 / 마지막 쪽"),
            ("Ctrl+G", "쪽 번호 넣고 Enter"),
            ("마우스 휠, ↑ / ↓", "위아래로 스크롤"),
        ]),
        ("책갈피 (PDF)",
        [
            ("Ctrl+B", "지금 쪽에 책갈피 꽂기 / 빼기"),
            ("패널의 책갈피 탭", "누르면 그 쪽으로. ✎ 로 이름 바꾸기, × 로 지우기"),
            ("F2, Delete", "고른 책갈피 이름 바꾸기, 지우기"),
        ]),
        ("AI 요약 (PDF)",
        [
            ("Ctrl+Shift+A", "AI 요약 패널 열고 닫기 (핵심 요약·계약서 점검·문서 Q&A)"),
            ("설정·플랜", "내 Gemini API 키를 넣거나 Pro 라이선스를 등록"),
            ("p.N 단추", "그 쪽으로 이동하고 인용 문구를 잠시 강조"),
            ("형광펜 단추", "인용 문구에 형광펜을 칠해 남기기 (Ctrl+Z 로 취소)"),
            ("Esc", "패널 안에서: 요청 취소, 요청이 없으면 패널 닫기"),
        ]),
        ("그림과 문서 정보 (PDF)",
        [
            ("Ctrl+Shift+S", "지금 쪽을 PNG 그림으로 저장 (200 DPI)"),
            ("Ctrl+Shift+C", "영역 고르기: 끌어서 고른 부분이 클립보드에 복사돼요 (Esc 취소)"),
            ("Ctrl+D", "문서 정보 (제목·작성자·PDF 버전·쪽 크기 등)"),
        ]),
        ("보기",
        [
            ("보기 ▾", "두 쪽 나란히 보기, 첫 쪽(표지) 따로 보기"),
            ("Ctrl+휠", "확대 / 축소"),
            ("Ctrl++ / Ctrl+-", "확대 / 축소"),
            ("Ctrl+0", "너비 맞춤"),
            ("F4", "미리보기·목차 패널 열고 닫기"),
            ("Ctrl+R", "오른쪽으로 90° 회전"),
            ("Ctrl+Shift+R", "왼쪽으로 90° 회전"),
            ("F11", "전체 화면 (F11 또는 Esc 로 돌아오기)"),
            ("F5", "발표 모드: 한 쪽씩 화면에 맞춰 보기"),
            ("클릭, → ↓ Space", "발표 중 다음 쪽 (← ↑ 는 이전 쪽, Esc 나 F5 로 끝내기)"),
            ("링크 클릭", "문서 안 링크는 그 쪽으로, 웹 주소는 확인 후 열기"),
        ]),
        ("도움말",
        [
            ("F1", "이 창 열기"),
            ("Esc", "이 창 닫기"),
        ]),
    ];

    public HelpWindow()
    {
        InitializeComponent();
        ThemeManager.Attach(this);
        foreach (var (group, rows) in Shortcuts)
        {
            Groups.Children.Add(new TextBlock { Text = group, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 8, 0, 4) });
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(190) });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < rows.Length; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var key = new TextBlock { Text = rows[i].Keys, Margin = new Thickness(0, 2, 8, 2), TextWrapping = TextWrapping.Wrap };
                var text = new TextBlock { Text = rows[i].Text, Margin = new Thickness(0, 2, 0, 2), TextWrapping = TextWrapping.Wrap };
                Grid.SetRow(key, i); Grid.SetRow(text, i); Grid.SetColumn(text, 1);
                grid.Children.Add(key); grid.Children.Add(text);
            }
            Groups.Children.Add(grid);
        }
    }
}
