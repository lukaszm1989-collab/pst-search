# Wyszukiwarka PST

Aplikacja na Windows do przeszukiwania wielu (także bardzo dużych, kilkudziesięciogigabajtowych) plików
Outlooka **PST/OST**. Indeksuje wszystkie wiadomości raz, a potem wyszukuje w ułamku sekundy po:

- temacie, treści, nadawcy, odbiorcach (Do/DW/UDW),
- dacie (zakres od–do), folderze, pliku PST,
- **nazwach i treści załączników**: PDF, Word (DOCX, DOC), Excel (XLSX, XLS), PowerPoint (PPTX),
  OpenDocument, RTF, HTML, TXT/CSV/XML, EML, ZIP (także pliki w środku), załączone wiadomości e-mail.
  Inne formaty – przez filtry Windows (IFilter), jeśli są zainstalowane (np. Office, Adobe Reader).

Polski analizator (Stempel) znajduje odmiany słów: `faktura` znajdzie też „faktury”, „fakturą”, „fakturę”.

## Uruchomienie

Pobierz `PstSearch.exe` z zakładki **Actions → najnowszy build → Artifacts** (albo z **Releases**)
i uruchom. Nie trzeba instalować .NET.

1. **Dodaj pliki…** – wybierz jeden lub kilka plików `.pst`. Indeksowanie rusza automatycznie, w tle.
   Pliki PST są otwierane **tylko do odczytu**.
2. Można już szukać w trakcie indeksowania (wyniki dochodzą na bieżąco).
3. Indeksowanie można przerwać (**Zatrzymaj** albo zamknięcie programu) – postęp jest zapisany i przy
   następnym uruchomieniu program kontynuuje od miejsca przerwania.
4. **Aktualizuj indeks** – dla plików, które się zmieniły, dodaje tylko nowe wiadomości i usuwa skasowane.

Jeśli plik jest otwarty w Outlooku, Outlook może go blokować – zamknij Outlooka albo odłącz ten plik w Outlooku
na czas indeksowania.

### Składnia wyszukiwania

| Wpisz | Znaczenie |
|---|---|
| `umowa najmu` | oba słowa (w dowolnych polach) |
| `"umowa najmu"` | dokładna fraza |
| `umowa OR aneks` | jedno z dwóch |
| `umowa -aneks` | bez słowa „aneks” |
| `fakt*` | słowa zaczynające się od „fakt” |
| `subject:faktura from:kowalski` | konkretne pola (`subject`, `body`, `from`, `to`, `cc`, `att_name`, `att_content`, `folder`) |

Przycisk **Filtry** pokazuje osobne pola: temat, treść, od, do, nazwa i treść załącznika, daty, „tylko z załącznikami”,
plik PST i folder. Wyniki można wyeksportować do CSV, a załączniki otworzyć lub zapisać na dysk.

## Gdzie są dane

Indeks i lista plików: `%LOCALAPPDATA%\PstSearch` (`index\`, `sources.json`, `errors.log`).
Można to zmienić zmienną środowiskową `PSTSEARCH_DATA`. Indeks zajmuje zwykle 20–50% rozmiaru plików PST
(zależnie od ilości tekstu w załącznikach).

## Wiersz poleceń

`pstsearch.exe` używa tego samego indeksu:

```
pstsearch index  "%LOCALAPPDATA%\PstSearch\index" D:\poczta\archiwum.pst
pstsearch search "%LOCALAPPDATA%\PstSearch\index" "umowa najmu"
pstsearch dump   D:\poczta\archiwum.pst
```

## Budowanie ze źródeł

Wymaga .NET 8 SDK.

```
dotnet test
dotnet publish src/PstSearch.App -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -o publish
```

## Architektura

```
src/PstSearch.Core      rdzeń (net8.0, bez zależności od Windows)
  Pst/                  odczyt PST przez XstReader.Api – strumieniowo, węzeł po węźle
  Extraction/           tekst z załączników (PdfPig, OpenXML, NPOI, MimeKit, własne RTF/DOC)
  Indexing/             indeks Lucene.NET 4.8 + indeksowanie równoległe i przyrostowe
  Search/               model zapytań i wyników
src/PstSearch.App       aplikacja WPF (MVVM), filtry IFilter Windows
src/PstSearch.Cli       narzędzie wiersza poleceń
tests/                  testy xUnit
```

- Jeden wątek czyta PST (biblioteka nie jest wielowątkowa), kilka wątków wyciąga tekst z załączników i dodaje
  dokumenty do indeksu.
- Każda wiadomość ma identyfikator `{plik}/{folder NID}/{wiadomość NID}`; przy kolejnym przebiegu już zaindeksowane
  wiadomości są pomijane bez czytania ich treści, więc wznowienie i aktualizacja są szybkie.
- Indeks jest zapisywany (commit) co 30 s.
- Załączniki > 100 MB są indeksowane tylko po nazwie; tekst załącznika jest obcinany do 2 mln znaków.

Licencje bibliotek: XstReader.Api (Ms-PL), Lucene.NET (Apache-2.0), PdfPig (Apache-2.0),
DocumentFormat.OpenXml (MIT), NPOI 2.7 (Apache-2.0), MimeKit (MIT), HtmlAgilityPack (MIT),
CommunityToolkit.Mvvm (MIT).
