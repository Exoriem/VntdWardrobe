# Vntd Wardrobe

Program na Windows: wrzucasz zdjęcia rzeczy, AI pisze ogłoszenie na Vinted i szacuje cenę.

Pobierz `VntdWardrobe.exe` z [najnowszego wydania](https://github.com/Exoriem/VntdWardrobe/releases/latest) i uruchom. Nic nie trzeba instalować.

Niezależny projekt, niezwiązany z firmą Vinted.

## Połączenie z AI

**Klucz API (jedno kliknięcie w programie).** Ustawienia → dostawca → „Zdobądź klucz” → wklej → „Sprawdź połączenie”.

- Google Gemini: modele Flash mają darmowy limit. Wyszukiwanie cen w internecie wymaga płatnego planu, bez niego wycena jest szacunkiem z wiedzy AI.
- OpenAI i Claude: płatne za użycie, osobno od abonamentów ChatGPT i Claude.
- Inny / lokalny: dowolny serwer zgodny z OpenAI Chat Completions, np. Ollama z modelem widzącym obrazy.

**Bez klucza.** Przycisk „Bez klucza: przez czat w przeglądarce” kopiuje gotową instrukcję i otwiera Gemini oraz folder ze zdjęciami. Odpowiedź wklejasz do programu.

## Towar i zyski

- **Nowy przedmiot:** przeciągnij wszystkie jego zdjęcia, wpisz nazwę i koszt, Enter. Grupa dobiera się sama po nazwie. Gdy każde zdjęcie to coś innego, kliknij „Każde zdjęcie to osobny przedmiot”.
- **Nazwa i grupa:** kliknij je na liście albo na karcie, żeby zmienić.
- **Cena sprzedaży:** u sprzedanych kliknij na liście zysk albo „Wpisz cenę”.
- **Karta przedmiotu:** kliknij zdjęcie albo puste miejsce wiersza na liście. Zdjęcia, ogłoszenie, cena i zysk są obok siebie na jednym ekranie. Esc wraca do listy.
- **Wiele naraz:** Ctrl + klik zaznacza kolejne przedmioty, a Shift + klik wszystkie po drodze. Prawy przycisk zmienia wtedy status, grupę albo usuwa wszystkie zaznaczone, a przeciągnięcie przenosi je razem do grupy.
- **Zawsze na wierzchu:** pinezka na górnym pasku, obok minimalizowania.
- **Przewijanie:** w Ustawieniach, w zakładce „Towar i zyski”, wybierzesz, o ile przedmiotów przesuwa listę jeden ruch kółka.
- **Sortowanie:** wybierz kolejność nad listą, a przycisk ze strzałkami ją odwraca.
- **Grupy:** przycisk „Nowa” albo „Nowa grupa…” na liście wyboru. Ikonka dobiera się po nazwie, można ją zmienić razem z kolorem.
- **Rzecz bez zdjęcia** dostaje ikonkę po słowie w nazwie, np. „bluza” albo „buty”, a gdy go nie ma, ikonkę grupy.
- **Podliczenia:** wydatki liczą się według daty zakupu, sprzedaż i zysk według daty sprzedaży. Zysk to cena sprzedaży minus cena zakupu i dodatkowe koszty. Pusty koszt liczy się jako zero.
- **Kopia w chmurze:** menu Plik → „Kopia w chmurze…”. Program zapisuje dane i zdjęcia w folderze zainstalowanego Dysku Google, OneDrive albo Dropboxa, kilkanaście sekund po każdej zmianie i przy zamykaniu. Do chmury wysyła je program dysku. Zostają kopie z ostatnich 14 dni używania i można wrócić do każdej z nich.
- **Zapis do pliku:** menu Plik → „Zapisz do pliku” (Ctrl+S) tworzy jeden ZIP z przedmiotami, ogłoszeniami, zdjęciami i wyglądem grup (bez klucza API). „Wczytaj z pliku” (Ctrl+O) dołącza go do obecnych danych albo je zastępuje. Kopia sprzed wczytania trafia do `%LOCALAPPDATA%\VntdWardrobe\kopie`, program trzyma 5 ostatnich.

## Warto wiedzieć

- Ctrl+F szuka w towarze, Ctrl+N dodaje przedmiot, a Esc wraca do listy. Wszystkie skróty pokazuje F1.
- Ctrl+Z cofa każdą zmianę (pola, zdjęcia, grupy, usunięte przedmioty), a Ctrl+Y albo Ctrl+Shift+Z ją przywraca. Historia działa do zamknięcia programu.
- Prawy przycisk na przedmiocie albo grupie otwiera menu: zmiana statusu, wystawianie, kopiowanie, usuwanie i inne.
- Przeciągnij przedmiot z listy na grupę po lewej, żeby go przenieść. Przeciągnij grupę, żeby zmienić kolejność.
- Kolor tła rzeczy to jej status: fiolet na stanie, żółty wystawione, zielony sprzedane. Każda grupa ma własny kolor, zmienisz go prawym przyciskiem, razem z ikonką.
- Motyw kolorów (6 ciemnych i jasny) wybierzesz w Ustawieniach.
- Program nie loguje się na Vinted i niczego sam nie wystawia. Otwiera stronę dodawania i przygotowuje teksty oraz ponumerowane zdjęcia.
- Dane są w `%LOCALAPPDATA%\VntdWardrobe`. Klucz jest zaszyfrowany przez Windows. Dane ze starszej wersji (folder `VintedWardrobe`) program przenosi sam.
- Emoji w oknie programu są jednokolorowe, na Vinted będą kolorowe.
- Zdjęcia HEIC z iPhone'a wymagają darmowego rozszerzenia „Rozszerzenia obrazu HEIF” ze sklepu Microsoft.

## Dla programisty

`dotnet test tests` uruchamia testy, `.\build.ps1` buduje plik .exe. Instrukcja dla AI jest w `src\Prompt.cs`.
