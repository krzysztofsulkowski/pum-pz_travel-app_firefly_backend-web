# Firefly – Backend & Web

Aplikacja turystyczna – dziennik podróży.

Projekt zespołowy 2026/2027.

## Test GitHub Flow
Test zabezpieczenia gałęzi main.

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
osadzonych granic, TestServer oraz wyłącznie tymczasowej bazy SQLite w pamięci
do sprawdzenia zapisu/edycji; nie zastępują testów integracyjnych PostgreSQL.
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
