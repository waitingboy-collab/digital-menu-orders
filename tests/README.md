# Тестове на дигиталното меню

End-to-end тестове с **C# / .NET 10, Playwright и NUnit**. Пускат се сами в GitHub Actions при всяко качване в `main` и при всеки pull request.

*End-to-end tests for the digital menu (guest menu, admin panel, live orders board). They run against an in-memory fake of Supabase, so no real data is ever touched and no secrets are needed.*

## Какво покриват

| Файл | Какво проверява |
| --- | --- |
| `Client/OrderingTests.cs` | Меню, търсене, количка, поръчка, номер на маса (1–999) на 9 езика, наличност, маса от QR код, резервация |
| `Client/ReservationValidationTests.cs` | Проверки във формата за резервация: брой хора, телефон, дата и час по София, съобщения до полетата на 9 езика |
| `Client/GuestLanguageTests.cs` | Смяна на езика за гостите |
| `Staff/AdminTests.cs` | Вход, артикули, резервации, модули, превод на менюто, сигурност |
| `Staff/OrdersBoardTests.cs` | Табло с поръчки, спешни поръчки, пътят от госта до кухнята, сигурност |
| `Staff/TranslateApiTests.cs` | `api/translate.js`: само за администратор, ограничен брой и дължина на текстовете |
| `Staff/StaffLanguageTests.cs` | Пълнота на преводите и смяна на езика за персонала |

## Без истински данни

`Support/FakeSupabase.cs` прихваща всички заявки към Supabase и държи данните в паметта. Тестовете не създават поръчки в истинското заведение и не искат пароли. Началните данни са в `Support/TestData.cs`.

## Пускане на компютъра (Windows)

```powershell
cd tests\DigitalMenu.Tests
dotnet build
powershell -ExecutionPolicy Bypass -File bin\Debug\net10.0\playwright.ps1 install chromium   # само първия път
dotnet test
```

За да гледаш браузъра, докато тестовете вървят: `$env:HEADED=1; dotnet test`

## Доклад от GitHub Actions

Отвори таб **Actions** → последното пускане → **Artifacts** → `doklad-ot-testovete`.

- `doklad.html`: списък с всички тестове и резултата им
- `failures/`: снимка на екрана и запис (`.zip`) за всеки провален тест. Записът се отваря на https://trace.playwright.dev
