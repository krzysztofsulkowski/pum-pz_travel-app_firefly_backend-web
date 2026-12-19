# Firefly – Backend & Web

Aplikacja turystyczna – dziennik podróży.

Projekt zespołowy 2026/2027.

## Test GitHub Flow
Test zabezpieczenia gałęzi main.

## Statystyki podróżnicze (Issue #9, kontrakt dla Mobile #16)

`GET /api/trips/statistics` zwraca statystyki **wyłącznie zalogowanego użytkownika**.
Wymaga `Authorization: Bearer <access-token>`; nie przyjmuje identyfikatora innego
użytkownika. Opcjonalne `?year=2026` ogranicza wynik do roku 1–9999.

```json
{
  "year": 2026,
  "tripCount": 3,
  "visitedCountryCount": 2,
  "placeCount": 8,
  "totalDistanceKilometers": 150.25,
  "distanceByTransportKilometers": {
    "car": 100,
    "plane": 0,
    "train": 30.25,
    "other": 20
  }
}
```

Przykład ilustruje kontrakt; brak podróży zwraca HTTP 200 z zerami i wszystkimi
czterema polami transportu. Bez filtra `year` ma wartość `null`. Kilometry są
liczbami zmiennoprzecinkowymi bez zaokrąglania do prezentacji; Mobile #16 powinien
formatować je dopiero w interfejsie.

- **Lata zgodne z globalną mapą mobilną #14/#15:** podróż jest uwzględniana, gdy
  jej zakres lat zawiera wybrany rok, włącznie z obydwoma końcami. Przy jednej dacie
  używa się jej roku; bez obu dat rekord występuje tylko w całej historii. Do każdego
  pasującego roku wchodzi cała podróż, jej punkty, kraje i dystans — bez proporcjonalnego
  podziału odcinków. Daty punktów i data utworzenia nie zastępują dat podróży.
- **Wyjazdy i miejsca:** `tripCount` obejmuje także starsze podróże bez punktów.
  `placeCount` oznacza liczbę zapisanych punktów; powtórne wizyty i punkty o tej samej
  nazwie/lokalizacji są liczone osobno, zgodnie z liczbą punktów na mapie.
- **Kraje:** unikalne, znormalizowane kody z zapisanych `TripCountries`, z co najmniej
  jednym `isTransitOnly=false` w wybranych podróżach. Sam tranzyt nie zwiększa wyniku.
  Brak zapisanych krajów daje zero; mobilka nie powinna wykrywać ich ponownie.
- **Dystans:** zapisane dodatnie, skończone dystanse odcinków przy punktach o
  `orderIndex>0`. Środek transportu punktu oznacza odcinek przyjazdowy. Zachowany kod
  transportu jest używany także po dezaktywacji środka transportu w słowniku.
  `car`, `plane`, `train` mają własne pola; pieszo, rower, autobus, prom, `other`,
  nieznany kod i brak transportu trafiają do `other`.
- **Starsze metryki:** dla każdej podróży dystans to większa z sumy poprawnych
  odcinków i poprawnego `TotalDistanceMeters`. Ewentualna nadwyżka zapisanego dystansu
  całkowitego ponad przypisane odcinki trafia do `other`. Dzięki temu zachowujemy
  dystans rekordów bez punktów i nie zaniżamy znanych odcinków. Null, zero, ujemne
  i nieskończone metryki nie dodają dystansu. Nie ma podwójnego zliczania; podział
  sumuje się do dystansu całkowitego z dokładnością liczb zmiennoprzecinkowych.

HTTP 400 oznacza niepoprawny rok (także tekst zamiast liczby), 401 brak poprawnej
tożsamości, a 500 błąd odczytu danych w istniejącym formacie ProblemDetails
(`type=/errors/Server.DataProcessingError`, bez szczegółów wewnętrznych).
Swagger/OpenAPI `/swagger/v1/swagger.json` opisuje parametry, DTO i statusy.
Przy błędzie klient powinien zachować komunikat/ponowienie zamiast przedstawiać zera.

Obliczenia korzystają wyłącznie z zapisanych danych: **bez Geoapify, trasowania,
geokodowania, nowych zależności i migracji**. Trzy agregujące zapytania SQL obejmują
tylko właściciela i wybrany zakres, korzystają z istniejących indeksów użytkownika
i powiązań podróży, nie pobierają geometrii ani pełnych encji i nie zależą od
limitów stronicowania listy. Wynik jest liczony przy każdym żądaniu, bez cache.

Testy statystyk domyślnie używają SQLite w pamięci. Aby sprawdzić rzeczywiste SQL
PostgreSQL, ustaw `FIREFLY_TEST_POSTGRES` na połączenie do **osobnej, tymczasowej
instancji testowej** i uruchom `dotnet test Firefly.Api.Tests/Firefly.Api.Tests.csproj`.
Użytkownik testowy bazy musi móc tworzyć bazy i rozszerzenie `pg_trgm`. Każdy test
tworzy losową bazę `firefly_statistics_tests_<guid>` i usuwa wyłącznie tę bazę po
zakończeniu. Nie kieruj testów do instancji produkcyjnej lub współdzielonej.
TestServer nie uruchamia `Program.cs`, migracji, seederów ani integracji zewnętrznych.

Ręcznie na środowisku testowym: porównaj całą historię i wybrany rok, podróż
wieloletnią, jedną/brak dat, powtórne punkty, kraj odwiedzony po tranzycie oraz
starszy dystans bez punktów. Po edycji/usunięciu podróży pobierz statystyki ponownie.
Sprawdź też brak JWT i `?year=0`/`?year=abc`. Produkcyjnej bazy nie trzeba uruchamiać.

Weryfikacja Issue #9: kompilacja API i testów poprawna; **41 testów** pełnej regresji
przeszło (nowe testy statystyk na izolowanym PostgreSQL 17), dodatkowo **9 testów
statystyk** przeszło na SQLite. Sprawdzono rzeczywisty kontrakt HTTP i OpenAPI,
własność danych, błędy, anulowanie, stare rekordy, granice lat i trzy zapytania SQL
dla 205 podróży. Formatowanie zmienionych plików zweryfikowano przez
`dotnet format --verify-no-changes --no-restore --include ...`. Pozostały istniejące
ostrzeżenia nullable/przestarzałego API oraz NuGet NU1902/NU1903 dotyczące używanych
wcześniej pakietów; nie aktualizowano zależności w ramach tego Issue. Testy nie
uruchamiały właściwej aplikacji ani produkcyjnej bazy.

## Routing i wyszukiwanie miejsc (Issue #8)

API oblicza metryki i geometrię podróży oraz kraje odwiedzone/tranzytowe.
Podgląd i zapis korzystają z tego samego serwisu. Nie jest potrzebna nowa migracja
ani dodatkowa usługa bazy danych. Istniejące rekordy nie są masowo przeliczane.

### Usługi, limity i licencje

- **Geoapify**: autouzupełnianie miejscowości (`type=city`) i trasy samochodowe
  (`mode=drive`) po rzeczywistej sieci dróg. Darmowe konto i klucz bez karty:
  [Free plan](https://www.geoapify.com/pricing/) — 3000 kredytów/dzień łącznie dla
  darmowych projektów konta, maksymalnie 5 zapytań/s. Autocomplete kosztuje 1 kredyt;
  [routing](https://apidocs.geoapify.com/docs/routing/) między dwoma punktami kosztuje
  1 kredyt plus 1 za każde pełne 500 km. Jedna podróż może wymagać wielu zapytań.
  Limity i warunki sprawdzono 2026-12-17; mogą się zmienić.
- Free wymaga widocznej atrybucji **Powered by Geoapify** z linkiem oraz
  **© OpenStreetMap contributors** z linkiem do
  [licencji danych ODbL](https://www.openstreetmap.org/copyright).
  Odpowiedzi zawierają `attribution`, a szczegóły zapisanej podróży
  `routingAttribution`; klient powinien wyświetlać te informacje przy wynikach/mapie.
  [Warunki Geoapify](https://www.geoapify.com/terms-and-conditions/) i
  [autocomplete](https://www.geoapify.com/address-autocomplete/) dopuszczają
  przechowywanie wyników z atrybucją; nie usuwaj informacji o pochodzeniu danych.
  Zapytania wysyłają dostawcy tekst wyszukiwania lub współrzędne, bez JWT użytkownika.
- **Natural Earth v5.1.2**, granice Admin 0 w skali 1:10 mln, WGS84,
  [public domain](https://www.naturalearthdata.com/about/terms-of-use/): lokalne
  wykrywanie krajów bez klucza i limitu zapytań. **NetTopologySuite 2.6.0**
  ([BSD-3-Clause](https://github.com/NetTopologySuite/NetTopologySuite/blob/v2.6.0/License.md))
  sprawdza punkty i przecięcia całej geometrii trasy z poligonami, zamiast próbkowania
  co kilka kilometrów. Dane są osadzone w assembly; źródło, checksum i odtwarzanie
  pliku opisano w [NOTICE](Firefly.Api/Data/NOTICE.md).

Publiczny Nominatim nie został wybrany: jego
[polityka](https://operations.osmfoundation.org/policies/nominatim/) zabrania autouzupełniania.
Publiczny [Photon](https://github.com/komoot/photon#demo-server) jest serwerem demonstracyjnym do okazjonalnych wyszukiwań,
bez gwarantowanych limitów/dostępności. Geoapify zapewnia jeden klucz dla obu API.

### Konfiguracja i uruchomienie

Wymagany SDK .NET 10 i dotychczasowe środowisko PostgreSQL/Identity.
Klucz ustaw w prywatnym `.env` jako `Routing__ApiKey=...`, zmiennej środowiskowej
albo User Secrets pod nazwą `Routing:ApiKey`. Nigdy nie commituj klucza.
Opcjonalnie: `Routing__TimeoutSeconds` (domyślnie 10, zakres 1–30) i
`Routing__CacheMinutes` (domyślnie 60, zakres 1–1440).

Bez klucza nadal działają obliczenia lokalne, podróże bez punktów i odcinki
uproszczone/lotnicze. Wyszukiwanie i niezerowe odcinki samochodowe zwracają wtedy
503 `Routing.NotConfigured`. Błąd dostawcy nie jest zastępowany fikcyjną trasą drogową.

```powershell
dotnet build Firefly.Api/Firefly.Api.csproj
dotnet test Firefly.Api.Tests/Firefly.Api.Tests.csproj
dotnet run --project Firefly.Api/Firefly.Api.csproj --launch-profile http
```

**Uwaga:** istniejący start API automatycznie wykonuje migracje i seedowanie.
Przed `dotnet run` sprawdź konfigurację docelowej lokalnej bazy. Testy nie uruchamiają
`Program.cs`, migracji ani usług zewnętrznych. Używają mockowanego HTTP,
osadzonych granic i TestServer. Testy routingu korzystają z SQLite w pamięci;
testy statystyk obsługują również izolowany PostgreSQL opisany wyżej.
Solucja zawiera też projekt Docker Compose; zwykłe CLI najlepiej kierować na `.csproj`.

### Kontrakty dla klientów

Wszystkie endpointy poniżej wymagają `Authorization: Bearer <access-token>`.
JWT pozostaje wyłącznie w komunikacji klient → Firefly.
Swagger/OpenAPI w Development: `/swagger`, dokument `/swagger/v1/swagger.json`.
XML documentation jest generowana podczas kompilacji.

| Endpoint | Kontrakt |
| --- | --- |
| `GET /api/places/search?query=Wroc&limit=5&language=pl` | `query`: 3–100 znaków, `limit`: 1–10 (domyślnie 5), język `pl`, `en`, `de` (domyślnie `pl`). Odpowiedź: `{places:[{name,formatted,latitude,longitude,countryCode,countryName,externalPlaceId}],attribution}`. Brak wyników: pusta lista. |
| `GET /api/trips/transport-modes` | Istniejący słownik aktywnych środków transportu. Używaj zwróconych `id`; nie wpisuj GUID-ów na stałe. |
| `POST /api/trips/route-preview` | Body `{stops:[...]}` zgodne z istniejącym `TripStopInputDto`, maks. 50 punktów; `[]` jest dozwolone, `null` jest błędem. Bez zapisu do bazy. |
| `POST /api/trips`, `PUT /api/trips/{tripId}` | Istniejące create/update DTO. Backend ponownie oblicza metryki, geometrię i kraje przed zapisem. Nie trzeba przesyłać wyniku podglądu. |
| `GET /api/trips/{tripId}` | Istniejące szczegóły wraz z obliczoną `routeGeometry`, metrykami odcinków w `stops`, `countries` i dodatkowym `routingAttribution`. |
| `GET /api/trips/visited-countries` | Istniejąca lista unikalnych państw użytkownika. `isTransitOnly=false`, jeżeli istnieje choć jedna podróż z punktem w tym państwie. |

Przykład podglądu bez wskazanego środka transportu (połączenie uproszczone):

```json
{
  "stops": [
    { "name": "Berlin", "latitude": 52.52, "longitude": 13.405 },
    { "name": "Vienna", "latitude": 48.208, "longitude": 16.373 }
  ]
}
```

By wyznaczyć drogę, dodaj do **drugiego** punktu `transportModeId` dla `car`
ze słownika. Środek transportu punktu opisuje odcinek **od poprzedniego punktu**.
Seeder uzupełnia słownik o `other` (Inny), bez zmiany istniejących identyfikatorów.
Kolejność tablicy jest kolejnością podróży; pierwszy punkt nie ma poprzedniego
odcinka. Autocomplete może dostarczyć `name`, `latitude`, `longitude` i
`externalPlaceId` dla późniejszego zapisu.

Podgląd zwraca `totalDistanceMeters`, `totalDurationSeconds`, `routeGeometry`,
`stops`, `legs`, `countries`, `warnings` i `attribution`.
`stops` zawiera obliczone kraje i `distanceFromPreviousMeters`/
`durationFromPreviousSeconds` w tej samej kolejności, co wejście.
Każdy `leg` zawiera indeksy `fromStopIndex`/`toStopIndex`, `transportModeCode`,
`distanceMeters`, `durationSeconds` i obiekt GeoJSON `geometry`.
`routeGeometry` pozostaje **stringiem zawierającym GeoJSON FeatureCollection**,
zgodnie z dotychczasowym typem pola. Klient parsuje ten string jako JSON do mapy.
Każdy Feature to jeden odcinek z metrykami i MultiLineString;
współrzędne GeoJSON mają kolejność **[longitude, latitude]**, w stopniach WGS84.
Przecięcia południka 180° są rozdzielane na osobne linie.

### Reguły obliczeń i kompatybilność

- `car`: droga i dystans/czas dostawcy. `plane`: łuk wielkiego koła i dystans
  geodezyjny na kuli (promień średni Ziemi); to wizualizacja, nie rzeczywista trasa lotu.
- `train` oraz pozostałe kody (w tym `walk`, `bike`, `bus`, `ferry`) i brak środka:
  uproszczone połączenie najkrótszym zakresem długości geograficznej, dystans
  geodezyjny. To nie jest rekonstrukcja torów ani trasy operatora.
- Nie szacujemy czasu lotów/połączeń uproszczonych: czas odcinka jest `null`;
  suma czasu to `null`, jeśli choć jeden niezerowy odcinek nie ma czasu.
  Zbieżne punkty mają dystans/czas 0; nie wywołują dostawcy.
- Kraje punktów są odwiedzone (`isTransitOnly=false`). Państwa przecięte
  niezerowym odcinkiem naziemnym, bez punktu w nich, są tranzytowe (`true`).
  Sam dotyk narożnika granicy nie dodaje państwa. Loty uwzględniają kraje punktów
  lądowania, nigdy państwa pod łukiem lotniczym.
- Rozpoznanie krajów dla uproszczonego odcinka dotyczy jego geometrii, nie faktycznej
  linii kolejowej/rejsu. Natural Earth ma zgeneralizowane granice; wybrzeża,
  małe/sporne terytoria wymagają oceny. Nieznany kraj nie jest zgadywany:
  `warnings` zawiera `CountryUnknown:<indeks>`. Połączenia uproszczone mają
  `SimplifiedConnection:<od>:<do>`. Ostrzeżenia są dostępne w podglądzie.
- Dotychczasowe pola wejściowe `totalDistanceMeters`, `totalDurationSeconds`,
  `routeGeometry`, `countries`, kraje i metryki punktów są nadal akceptowane
  jako poprawne składniowo pola DTO, ale **ignorowane** w obliczeniach/zapisie.
  Klient nie może dopisać sobie kraju lub dystansu. Pozostałe dane podróży i
  punktów zachowują dotychczasowe kontrakty.
- Pominięte `stops` oznacza `[]`, również przy edycji (pełny PUT, nie PATCH).
  Podróż bez punktów nadal się zapisuje; zapisane metryki i geometria są `null`,
  kraje są puste. Podgląd bez punktów zwraca dystans/czas 0 i geometrię `null`.
  Nie wymaga to zmiany obecnych formularzy tworzących podróże bez punktów.
- Nieudany routing przerywa create/update przed modyfikacją danych.
  Podgląd jest informacyjny; zapis może zwrócić inny wynik po wygaśnięciu cache.

### Odporność i obsługa błędów

Endpointy mają limity na użytkownika: wyszukiwanie 30/min, podgląd 10/min;
obowiązuje też istniejący globalny limiter API. Klient powinien stosować debounce
około 400 ms, anulować stare wyszukiwania i respektować 429 bez zapętlania retry.
Wywołania Geoapify są serializowane w jednej instancji, najwyżej 4/s,
z timeoutem obejmującym oczekiwanie na kolejkę i bez automatycznych powtórek.
Po upstream 429 respektowany jest `Retry-After` (1–3600 s, domyślnie 60 s).
Cache poprawnych wyników ma budżet rozmiaru 32 MiB (szacowanie według payloadu),
TTL domyślnie 60 min; identyczne
równoległe zapytania korzystają z jednego wywołania dostawcy. Błędy nie są cache'owane.
Klucz dostawcy nie trafia do odpowiedzi ani domyślnych logów HttpClient.

Limity i cache są lokalne dla procesu. Przy wielu replikach trzeba podzielić limit
konta lub dodać współdzielony limiter/cache; limit dziennych kredytów monitoruj
w panelu Geoapify. Obecna implementacja nie wymaga infrastruktury rozproszonej.

| HTTP | Znaczenie |
| --- | --- |
| 400 | Walidacja wejścia, nieaktywny/nieznany środek transportu. |
| 401 / 404 | Brak sesji / brak własnej podróży, zgodnie z istniejącym API. |
| 422 | `Routing.NoRoadRoute`: brak przejezdnego połączenia drogowego. |
| 429 | Lokalny limiter Firefly; ogranicz żądania. |
| 502 | `Routing.ProviderUnavailable` lub `Routing.InvalidResponse`. |
| 503 | `Routing.NotConfigured` lub `Routing.ProviderLimited`. |
| 504 | `Routing.Timeout`. |

Błędy serwisowe mają istniejący format ProblemDetails z `type=/errors/<kod>`.
Nie zapisuj podróży automatycznie ponownie po timeout bez sprawdzenia rezultatu.

### Ręczne sprawdzenie

Z kluczem i lokalną bazą sprawdź wyszukanie polskich nazw, wybór sugestii,
trasę samochodową Berlin–Wiedeń (CZ jako tranzyt), ten sam lot (bez CZ),
mapę GeoJSON i atrybucję, zapis/edycję oraz podróż bez punktów.
Zweryfikuj brak dostępu do cudzej podróży i reakcję klienta na błędy API.
Testy offline nie potwierdzają dostępności, kwoty konta ani dokładności żywego dostawcy.

## Społeczność i profile publiczne — Backend #10 / Mobile #17

Wszystkie endpointy wymagają JWT (`Authorization: Bearer ...`). Wykorzystują
aktualne `IsPublic`; nie wywołują Geoapify ani nie przeliczają zapisanych tras.

| GET | Odpowiedź 200 |
| --- | --- |
| `/api/community/users?query=alice&page=1&pageSize=20` | `PagedResult<PublicProfileDto>` — wyszukiwanie wyłącznie publicznych nazw użytkownika. |
| `/api/community/users/{userId}` | `PublicProfileDto`: wyłącznie `id`, `userName`, nullable `avatarUrl`, `isPublic=true`. |
| `/api/community/users/{userId}/trips?page=1&pageSize=20` | `PagedResult<TripListItemDto>` — istniejący kontrakt listy podróży, bez geometrii. |
| `/api/community/users/{userId}/trips/{tripId}` | Istniejący `TripDetailsDto`, w tym uporządkowane `stops`, `countries` i zapisana geometria. |
| `/api/community/users/{userId}/trips/{tripId}/route` | `tripId`, nullable `routeGeometry`, `routingAttribution`. |

`query` ma 2–100 znaków po usunięciu skrajnych spacji. Wyszukiwanie fragmentu
nazwy nie rozróżnia wielkości liter; `%`, `_` i `\` są znakami dosłownymi.
Nie wyszukuje po adresie e-mail. `page`: 1–1000000, domyślnie 1;
`pageSize`: 1–100, domyślnie 20. Obie listy zwracają obiekt:

```json
{
  "items": [],
  "totalCount": 0,
  "page": 1,
  "pageSize": 20,
  "hasMore": false
}
```

Profile są sortowane po znormalizowanej nazwie, następnie `id`; podróże po
`createdAt` malejąco, następnie `id`. Lista nie pobiera geometrii z bazy.
`routeGeometry` to istniejący **JSON-string GeoJSON FeatureCollection**,
WGS84 `[longitude, latitude]`, a nie obiekt JSON. Brak zapisanej geometrii
(np. starsza podróż) oznacza 200 z `routeGeometry=null`. Punkty i kolory
transportu można odczytać z istniejącego kontraktu szczegółów/GeoJSON.
Klient musi zachować atrybucję dostawców mapy oraz `routingAttribution`.

### Prywatność i błędy

Widoczność jest odczytywana z bazy przy każdym żądaniu, także dla szczegółów
i samej geometrii oraz przy bezpośrednim podaniu identyfikatorów. Odpowiedzi
mają `Cache-Control: no-store`. Profil prywatny zwraca **403** z
`type=/errors/Community.ProfilePrivate`, bez danych profilu i podróży.
Nieistniejący profil/podróż albo podróż innego właściciela zwraca **404**.
Prywatny profil nie pojawia się w wyszukiwaniu. Ten sam warunek obowiązuje
właściciela korzystającego z endpointów społeczności; własne dane pozostają
dostępne przez istniejące `/api/profile` i `/api/trips`.

Publiczny DTO nie zawiera e-maila, numeru telefonu, ról ani pól logowania.
Zmiana widoczności przez istniejące `PATCH /api/profile/visibility` blokuje
kolejne odczyty. Mobile #17 powinien usuwać wyświetlany/zapamiętany podgląd po
403; serwer nie może wycofać danych pobranych wcześniej przez odbiorcę.
Endpointy społeczności są wyłącznie do odczytu. Nie rozszerzają uprawnień
do zapisu/usuwania cudzych podróży w istniejącym API.

Wyszukiwanie ma limit 30 żądań/min/użytkownika, odczyty współdzielą limit
60/min/użytkownika. Dodatkowo obowiązuje dotychczasowy globalny limit
60/min/IP. Limity są lokalne dla procesu; klient powinien stosować debounce,
anulować nieaktualne wyszukiwania i unikać natychmiastowych powtórek po 429.
400 oznacza błędne parametry, 401 brak poprawnej sesji, 429 przekroczenie
limitu, 500 błąd odczytu. Błędy serwisowe używają istniejącego ProblemDetails;
walidacja modelu zwraca ValidationProblemDetails. 401/429 mogą mieć puste body.
Kontrakty i kody odpowiedzi są dostępne w OpenAPI.

Nie są wymagane nowe sekrety, zależności ani migracje. Testy obejmują
prywatność, zmianę widoczności bez odświeżenia śledzonej encji, paginację,
kontrakty HTTP/OpenAPI, limity, brak ujawniania prywatnych pól i brak zmian
uprawnień właściciela. Trzy testy wyszukiwania wymagają izolowanego PostgreSQL
przez `FIREFLY_TEST_POSTGRES` (ILIKE); pozostałe działają również na SQLite.
Testy tworzą i usuwają własne losowo nazwane bazy — nie wskazuj serwera
produkcyjnego ani współdzielonego. Nie uruchamiają startowych migracji/seedera API.

Ręcznie sprawdź na dwóch kontach: wyszukanie publicznej nazwy, stronicowanie,
otwarcie profilu i mapy podróży, zmianę profilu na prywatny oraz ponowny
odczyt tych samych URL (403), a także brak możliwości edycji cudzej podróży.

## Panel administratora — Issue #11

`Firefly.Admin` to osobna aplikacja ASP.NET Core Razor Pages (.NET 10), bez
nowych bibliotek i bez bezpośredniego dostępu do bazy. Ekran logowania i układ
panelu wykorzystują makiety zespołu, lokalne fonty z licencjami OFL i SVG.
Widok `/Users` jest zabezpieczonym miejscem na przyszły moduł #12; nie pobiera
listy użytkowników ani nie udostępnia operacji CRUD. Logi aplikacji, edycja
profilu, rejestracja, OAuth i reset hasła nie są implementowane w tym zadaniu.

### Uruchomienie lokalne

Wymagany SDK .NET 10 i zaufany certyfikat deweloperski HTTPS dla `localhost`.
Sprawdzenie certyfikatu: `dotnet dev-certs https --check`. Jeśli nie jest
zaufany, właściciel komputera może świadomie nadać zaufanie poleceniem
`dotnet dev-certs https --trust`; nie wyłączaj walidacji TLS w przeglądarce ani
w HttpClient.

Przed startem API wskaż **lokalną/testową bazę** w dotychczasowej konfiguracji.
API automatycznie wykonuje migracje i seedowanie. Nie wskazuj bazy produkcyjnej.
Administrator jest tworzony przez istniejący AdminSeeder z prywatnych ustawień
`ADMIN_EMAIL`, `ADMIN_USERNAME` (domyślnie `admin`) i `ADMIN_PASSWORD`, tylko
gdy rola nie ma jeszcze administratora. Nie ma nowych domyślnych haseł.

Uruchom w dwóch terminalach z katalogu repozytorium:

```powershell
dotnet run --project Firefly.Api/Firefly.Api.csproj --no-launch-profile --urls https://localhost:7106
dotnet run --project Firefly.Admin/Firefly.Admin.csproj --launch-profile https
```

Panel: **https://localhost:7181/Login**. Domyślne API:
`https://localhost:7106/api/`. Adres można zmienić przez `Api__BaseUrl`, np.
dla już uruchomionego, zgodnego API deweloperskiego:

```powershell
$env:Api__BaseUrl = 'http://127.0.0.1:5140/api/'
dotnet run --project Firefly.Admin/Firefly.Admin.csproj --launch-profile https
```

HTTP do API jest dopuszczony wyłącznie dla loopback w Development; panel nadal
używa HTTPS. W pozostałych środowiskach API musi mieć HTTPS. Nie są akceptowane
userinfo, query, fragment ani adres bez końcowego `/api/`. Przekierowania
HttpClient są wyłączone. API musi pochodzić z tej wersji #11 — starsza wersja
bez `admin-session` nie umożliwi dostępu. Panel nie ładuje repozytoryjnego `.env`;
korzysta ze standardowej konfiguracji ASP.NET Core i zmiennych środowiskowych.

### Autoryzacja i sesja

- Logowanie wykorzystuje **POST `/api/authentication/admin-login`**, istniejący
  AuthService/Identity, blokadę nieudanych logowań i LoginPolicy (5/min/IP API).
  Hasła, role i konta nie są obsługiwane drugim, równoległym mechanizmem.
- Nowy **GET `/api/authentication/admin-session`** wymaga JWT i aktualnej roli
  `Administrator`, potwierdzonego konta oraz braku aktywnej blokady w bazie.
  Zwraca tylko `id` i `userName`, 401 bez sesji albo 403 po utracie uprawnień.
  Ta sama polityka chroni istniejące `/api/admin-panel/users/*`.
- Nowe JWT administratorów zawierają standardowy claim stempla bezpieczeństwa
  Identity. Zmiana stempla (np. hasła) blokuje takie JWT na endpointach
  administracyjnych. Starsze JWT bez tego claimu nadal wymagają aktualnej roli
  i braku blokady, do upływu dotychczasowego terminu ważności. API zwykłych
  użytkowników zachowuje dotychczasowy kontrakt.
- Przeglądarka otrzymuje wyłącznie chronione ciasteczko sesji
  `__Host-Firefly.Admin`: `HttpOnly`, `Secure`, `SameSite=Strict`, bez Domain,
  Path `/`. JWT i refresh token pozostają w pamięci serwera, nie w HTML,
  localStorage, sessionStorage ani JavaScript. Cookie ma charakter sesyjny,
  a bilet uwierzytelnienia ma bezwzględny limit 4 godzin, bez sliding renewal.
- Każdy odczyt chronionego widoku ponownie sprawdza `admin-session`. Po 401
  następuje pojedyncze odświeżenie przez istniejący `refresh-token` i ponowna
  kontrola roli; operacje jednej sesji są serializowane, aby nie ścigać rotacji
  refresh tokena. 403, niepoprawne dane, błąd lub niedostępność API usuwają
  lokalną sesję i wymagają ponownego logowania — brak dostępu z cache roli.
- Wylogowanie wymaga potwierdzenia oraz POST z tokenem anty-CSRF. Usuwa sesję
  serwera i ciasteczko oraz próbuje unieważnić refresh token przez istniejący
  `logout`. Nawet przy awarii API stare ciasteczko nie przywraca dostępu.
  GET `/Logout` tylko pokazuje potwierdzenie. ReturnUrl dopuszcza wyłącznie
  lokalne przekierowania.
- Formularze Razor Pages mają ochronę anty-CSRF. Odpowiedzi używają `no-store`,
  CSP bez inline script/style, frame-ancestors none, nosniff i no-referrer;
  powrót z bfcache ponownie ładuje widok. JWT i refresh token nie trafiają do
  URL ani formularzy; token anty-CSRF pozostaje standardowym polem formularza.

Magazyn sesji jest lokalny dla pojedynczej instancji, z limitem 1024 wpisów;
restart lub usunięcie wpisu kończy sesję. Przy wielu replikach potrzebny byłby uzgodniony
wspólny magazyn lub przypięcie sesji. Klucze ASP.NET Core Data Protection są
przechowywane poza repozytorium zgodnie z konfiguracją środowiska; wdrożenie
musi zapewnić ich bezpieczną trwałość i ochronę. Nie dodano infrastruktury
rozproszonej ani migracji bazy danych.

### Weryfikacja

```powershell
dotnet build Firefly.Api.Tests/Firefly.Api.Tests.csproj -c Release
dotnet test Firefly.Api.Tests/Firefly.Api.Tests.csproj --filter 'FullyQualifiedName~Admin'
```

`AdminIdentityTests` używa rzeczywistego Identity/JWT na izolowanej bazie;
`AdminPanelTests` uruchamia Razor Pages i atrapę HTTP API. Obejmują odmowę
zwykłemu użytkownikowi, odebranie roli po wydaniu JWT, blokadę, usunięcie konta,
zmianę stempla, idempotencję seederów, CSRF, brak ujawnienia tokenów/hasła,
rotację przy równoległych żądaniach, wylogowanie i restart pamięci sesji.
Pełną regresję PostgreSQL uruchamiaj zgodnie z istniejącą instrukcją
`FIREFLY_TEST_POSTGRES`, wyłącznie na dedykowanym serwerze testowym.

Ręcznie w przeglądarce: zwykły użytkownik/nieprawidłowe hasło → brak dostępu;
administrator → szkielet panelu; wylogowanie → ponowny GET `/Users` wymaga
logowania. Na kontach testowych odbierz rolę albo zablokuj konto przy otwartym
panelu i odśwież — widok musi zniknąć. Sprawdź również małe okno i powiększenie.

Mechanizmy formularzy i kontroli sesji wykorzystują standardowe funkcje
[Razor Pages](https://learn.microsoft.com/aspnet/core/razor-pages/?view=aspnetcore-10.0),
[anty-CSRF](https://learn.microsoft.com/aspnet/core/security/anti-request-forgery?view=aspnetcore-10.0)
i [ValidatePrincipal](https://learn.microsoft.com/dotnet/api/microsoft.aspnetcore.authentication.cookies.cookieauthenticationevents.validateprincipal).
