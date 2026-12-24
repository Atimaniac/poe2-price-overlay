# PoE2 Price Overlay

**Strona i pobieranie:** https://atimaniac.github.io/poe2-price-overlay/

Nakładka do Path of Exile 2 do sprawdzania cen. Najeżdżasz na przedmiot w grze, naciskasz **Ctrl+D** i obok kursora pojawia się okno z najtańszymi ofertami z oficjalnego trade (pathofexile.com/trade2).

Nie wymaga instalowania niczego. Jest to jeden plik `.exe` zbudowany kompilatorem C#, który jest wbudowany w Windows (.NET Framework 4.x).

## Uruchomienie

1. Uruchom `bin\PoE2PriceOverlay.exe`. W zasobniku (obok zegara) pojawi się ikona „P”.
2. Przy pierwszym starcie program pobiera dane trade (statystyki, typy bazowe, ligi) do folderu `bin\cache`. Dane odświeżają się co 24 h.
3. Gra musi działać w trybie **Okno** albo **Okno bez ramki** (Windowed Fullscreen). W trybie pełnoekranowym nakładka nie będzie widoczna.
4. Najedź na przedmiot i naciśnij **Ctrl+D**.

**Start razem z Windows:** `powershell -ExecutionPolicy Bypass -File .\autostart.ps1` dodaje skrót do folderu Autostart. Z przełącznikiem `-Remove` skrót jest usuwany.

## Co robi

| Przedmiot | Sposób wyceny |
|---|---|
| Rzadki (rare) | Kategoria + rzadkość + zaznaczone mody. Domyślnie jak w Exiled Exchange 2: mod dodatni dostaje **min** = wartość − 10%, mod ujemny (np. „reduced …”) dostaje **max** = wartość + 10%. Przy kopiowaniu zaawansowanym granica jest przycinana do zakresu tieru. Opcjonalnie: tylko ta baza, iLvl. |
| Odporności | Program sumuje odporności ze wszystkich modów: implicit, explicit, runy, mody „do wszystkich żywiołów” i mieszane („Fire and Cold”). Zamiast pojedynczych odporności szuka po **sumie odporności na żywioły** (filtr pseudo z trade). Suma z chaosem jest dostępna jako opcja. |
| Broń | Liczy **DPS** z właściwości przedmiotu: obrażenia × ataki na sekundę, z jakością i modami lokalnymi. Pokazuje DPS łączny, fizyczny i od żywiołów, APS i szansę krytyczną. Domyślnie filtruje po dominującym typie DPS (minimum −10%) i odznacza mody, które DPS już obejmuje (dodane obrażenia, % obrażeń fizycznych, szybkość ataku). |
| Unikat | Nazwa + baza (opcjonalnie: skażony / nieskażony). |
| Magiczny / zwykły | Typ bazowy (+ mody dla magicznych). |
| Gem | Nazwa + poziom (+ jakość). |
| Waluty, runy, esencje, kamienie drogi (waystone), niecięte gemy i inne | **Giełda walut** (bulk exchange). Kurs za 1 sztukę i wartość całego stosu. Walutę płatności zmieniasz w oknie (exalted / divine / chaos). |

### Okno wyceny (wygląd i działanie jak w PoE Overlay II)

Układ okna odwzorowuje okno „Evaluate” z PoE Overlay II. Jedyna różnica: nakładka nie ma tła z grafiką z gry.

- **Pasek tytułu**: „PoE2 Price Overlay - Wycena (liga)”. Kliknięcie nazwy ligi zmienia ligę. Koło zębate otwiera ustawienia (auto-szukanie, zamykanie po kliknięciu poza oknem, kopiowanie zaawansowane, link do trade, folder programu). Przycisk ✕ zamyka okno.
- **Karta przedmiotu w stylu gry**: tabliczka z nazwą w kolorze rzadkości, potem właściwości (rzadkość, poziom przedmiotu, wymagany poziom, gniazda run, jakość, pancerz / unik / tarcza energii / duch, DPS, fizyczny i żywiołowy DPS, szansa krytyczna, ataki na sekundę) i mody. Wartości zmienione przez mody lub jakość są niebieskie, jak w grze.
- **Kliknięcie właściwości albo moda włącza lub wyłącza filtr.** Aktywny filtr ma szare tło. Po lewej jest **tier** (P = prefiks, S = sufiks, I = implicit, R = runa, Σ = suma odporności). Po prawej jest **roll**, czyli jak wysoko wylosowała się wartość w zakresie tieru. Po najechaniu widać nazwę moda, zakres i id filtra trade.
- **Panel boczny min / max** wystaje z prawej strony okna, na wysokości każdego filtra. Przy rzadkości jest lista: normalny / magiczny / rzadki / nieunikatowy. Wpisanie wartości włącza filtr.
- **„Pokaż N ukrytych modów”**: mody, które profil wyłączył, oraz linie nieznane trade są domyślnie schowane.
- **Jakość 20% (Q20)**: pancerz, unik, tarcza energii i fizyczny DPS są przeliczane na jakość 20% i z taką wartością trafiają do filtra, bo tak liczy je trade. Nie dotyczy przedmiotów skażonych, lustrzanych i uświęconych.
- **Wolne prefiksy / sufiksy**: ile modów można jeszcze dodać. Kliknięcie szuka przedmiotów z co najmniej tyloma wolnymi miejscami. Wymaga kopiowania zaawansowanego.
- **Sumy życia, many i atrybutów**: pojawiają się, gdy składają się na nie co najmniej dwa mody. Suma życia i many zastępuje pojedyncze mody, suma atrybutów jest opcjonalna.
- **Oznaczenia modów (prawy przycisk na modzie)**: ★ dobry, ⚠ niebezpieczny / słaby, ✖ „nie wchodzę” / zły. Program zapamiętuje je w `bin\marks.json` i przy następnym przedmiocie pokazuje podsumowanie na górze karty. Mapy i ekwipunek mają osobne oznaczenia. Wartość moda nie ma znaczenia.
- **Plakietka „Modyfikowalny” / „Skażony”**: kliknięcie włącza filtr skażenia.
- **Profile wyszukiwania**: **Baza do craftu** (sama baza + poziom przedmiotu, bez modów; dla zwykłych i magicznych przedmiotów), **Szybka wycena** (tylko najważniejsze: sumy, DPS, mody tieru 1–2), **Dokładnie** (każdy mod z dokładną wartością), **Szeroko (−10%)** (mody z min = wartość − 10%). Domyślny profil zależy od przedmiotu.
- **Szacowana wartość**: liczona z ofert. Bierze najtańszą ofertę od każdego sprzedawcy i podaje medianę 6 najtańszych, zakres 10 najtańszych i pewność (niska / średnia / wysoka, zależnie od liczby sprzedawców i rozrzutu cen). Wynik jest w ex albo div. PoE Overlay II liczy wycenę modelem ML na swoim serwerze, którego nie da się powtórzyć. Ta wycena nie zużywa dodatkowych zapytań.
- **Auto-szukanie 🔒**: po każdej zmianie filtra wyszukiwanie rusza samo (po 0,7 s, kilka kliknięć daje jedno zapytanie). Po wyłączeniu szukasz przyciskiem ⟳ albo Enterem. **Przywróć sugerowane filtry** ustawia filtry profilu od nowa.
- **Pasek wyników**: licznik „pobrane/wszystkie” (np. 10/221), link „pathofexile.com/trade” do tego wyszukiwania i ⟳ (wyszukaj ponownie z pominięciem pamięci).
- **Listy rozwijane**: waluta ceny (ekwiwalent ex, exalted lub divine, exalted, divine, chaos), rodzaj ofert (natychmiastowy wykup, wykup + osobiście, osobiście online…) i czas wystawienia (dowolny, do godziny … do 2 miesięcy). Wybór jest zapamiętywany.
- **Tabela ofert**: 👁, cena z ikoną waluty, iLvl, DPS (broń) / Q% / poziom gema, konto, kiedy dodano. Najechanie na 👁 pokazuje mody wystawionego przedmiotu i notatkę. Dwuklik kopiuje wiadomość do sprzedawcy, prawy przycisk otwiera menu. Na start pobieranych jest 10 ofert. Przewinięcie na koniec dociąga kolejne 10 (jedno zapytanie „fetch”, bez nowego wyszukiwania, do 100).
- **Giełda walut** (waluty, runy, esencje, waystone'y…): karta z nazwą i stosem, kurs „3 ⇄ 870 [ikona]” i „3 × 290”, wykres i zmiana ceny z **ostatnich 7 dni** (z poe.ninja, bez limitu trade), wybór waluty płatności i lista ofert z zapasem sprzedawcy.
- Ikony walut są pobierane raz z serwera obrazków trade i zapisywane w `bin\cache\icons`.
- **Esc** albo kliknięcie w grę zamyka okno.

## Menu ikony w zasobniku

- **Liga**: wybór ligi (domyślnie bieżąca liga softcore).
- **Oferty**: natychmiastowy wykup + online / tylko natychmiastowy wykup / online / wszystkie.
- **Sprawdź cenę przedmiotu ze schowka**: wycenia tekst przedmiotu, który jest już w schowku. Ten sam efekt daje dwuklik na ikonie.
- **Odśwież dane trade**: pobiera dane od nowa, np. po nowym patchu.

## Konfiguracja (`bin\config.json`)

```json
{
  "league": "Conquerors of Wraeclast",
  "status": "available",
  "hotkey": "Ctrl+D",
  "closeOnFocusLoss": true,
  "restoreClipboard": true,
  "advancedCopy": true,
  "autoSearch": true,
  "autoSearchDelayMs": 700,
  "modTolerancePercent": 10,
  "poesessid": "",
  "contact": "",
  "priceCurrency": "",
  "listedWithin": ""
}
```

- `hotkey`: na przykład `Ctrl+D`, `Alt+D`, `Ctrl+Shift+F1`. Po zmianie uruchom program ponownie.
- `restoreClipboard`: po skopiowaniu przedmiotu przywraca poprzednią zawartość schowka.
- `contact`: GGG prosi autorów narzędzi o kontakt w nagłówku User-Agent. Możesz tu wpisać swój e-mail, ale nie jest to wymagane.
- `poesessid`: zwykle niepotrzebne. Wpisz tu ciasteczko z przeglądarki tylko wtedy, gdy trade zacznie wymagać logowania.
- `priceCurrency`, `listedWithin`: waluta ceny i czas wystawienia z list rozwijanych w oknie (zapisywane same).

## Limity zapytań

Limity wyszukiwań trade są liczone na adres IP: 5 na 10 s, 15 na minutę, 30 na 5 minut i 600 na 6 godzin. Przekroczenie oznacza karę od 1 minuty do 1 godziny, a w tym czasie trade nie działa także w przeglądarce. Nakładka pilnuje, żeby do tego nie doszło:

- **Nie wysyła zapytania, które serwer by odrzucił.** Gdy nie ma wolnego miejsca, okno pokazuje odliczanie („Czekam na wolne miejsce w limicie trade: 4 s…”) i samo wyszukuje, gdy miejsce się zwolni.
- **Zapas około 20%:** wykorzystuje najwyżej 4 z 5, 12 z 15, 24 z 30 i 480 z 600 zapytań. Reszta zostaje na trade w przeglądarce.
- **Stan limitu jest zapisywany na dysku** (`bin\cache\ratelimit-*.json`). Ponownie uruchomiona nakładka i program testowy wiedzą o zapytaniach sprzed chwili, więc nie strzelają „na ślepo”.
- **Zapytania z innych źródeł:** licznik dolicza to, co serwer zgłasza w nagłówkach (np. trade w przeglądarce), osobno dla każdego limitu.
- **Pamięć wyników przez 3 minuty:** powrót do filtrów, które już były sprawdzane (np. mod wyłącz, potem włącz), albo ponowne Ctrl+D na tym samym przedmiocie nie wysyła zapytania. Pasek wyników ma wtedy dopisek „z pamięci”. Wycena i wykres z 7 dni nie zużywają zapytań trade, a kolejne oferty są dociągane po 10 tylko przy przewijaniu.
- **Jedno zapytanie naraz.** Zmiany zrobione w trakcie wyszukiwania są sprawdzane zaraz po nim, jednym zapytaniem. Zdezaktualizowane pobieranie ofert jest przerywane.
- **Zamknięcie okna** anuluje zaplanowane i oczekujące wyszukiwania.
- **Kursy walut** są pobierane najwyżej raz na 30 minut, w tle. Po błędzie następna próba jest dopiero po 5 minutach, a nie przy każdym wyszukiwaniu.
- **Ponawianie:** pobranie ofert (GET) jest powtarzane raz przy błędzie sieci lub 502/503/504. Wyszukiwanie (POST) nigdy nie jest powtarzane automatycznie.
- **Szybkie, wielokrotne Ctrl+D** (w ciągu 0,4 s) liczy się jako jedno naciśnięcie.

Nieprzewidziane błędy nie zamykają programu: są zapisywane w `bin\errors.log`, a okno pokazuje zrozumiały komunikat (brak internetu, przerwa techniczna trade, zła liga, odrzucony filtr).

## Budowanie ze źródeł

```powershell
powershell -ExecutionPolicy Bypass -File build.ps1 -Test
.\bin\PoE2PriceOverlay.Tests.exe          # test parsera na przykładowych przedmiotach
.\bin\PoE2PriceOverlay.Tests.exe --live   # + prawdziwe wyszukiwania na trade
.\bin\PoE2PriceOverlay.Tests.exe item.txt # test własnego tekstu przedmiotu
```

Pliki źródłowe w `src\`:
- `ItemParser.cs`: czyta tekst przedmiotu skopiowany z gry (Ctrl+C i Ctrl+Alt+C).
- `GameData.cs`: dopasowuje linie modów do identyfikatorów statystyk trade.
- `PriceService.cs`: buduje zapytania search/fetch/exchange.
- `TradeApi.cs`: obsługuje HTTP i limity zapytań.
- `OverlayForm.cs`: okno nakładki.
- `ModMarks.cs`: oznaczenia modów użytkownika.
- `Program.cs`: ikona w zasobniku i skrót klawiszowy.

## Ograniczenia

- Klient gry musi być w języku **angielskim**, bo teksty modów są dopasowywane do angielskich nazw z trade.
- Mody bez liczb (np. „Bow Attacks fire an additional Arrow”) mogą nie zostać rozpoznane. Niedopasowane mody z liczbami są pokazane na szaro z ✗.

Narzędzie działa jak inne dozwolone nakładki: jedno naciśnięcie klawisza wysyła do gry jedną akcję (Ctrl+C). Program nie czyta pamięci gry i nie ingeruje w nią.
