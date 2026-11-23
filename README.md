# Windows Sound Notifier

## Version 0.5.7 – håll program igång

Ny flik **Håll igång** med en lista över program som alltid ska vara igång, t.ex. Slack. Notifier kontrollerar listan var 50:e minut (valbart 5–1440 minuter, första kontrollen 2 minuter efter start) och startar det program som inte körs. **Lägg till öppet program…** visar program med öppet fönster, **Lägg till programfil…** tar en .exe och **Kontrollera nu** kör kontrollen direkt. Ett program räknas som igång om en process med samma namn körs, även om det bara ligger i systemfältet. Store-appar (som Slack) startas med sitt app-ID via Windows aktiveringstjänst, och vanliga program lämnas över till Windows skal (explorer). Därmed körs de utanför Notifiers MSIX-paket, så de skriver inte i paketets privata AppData och avslutas inte när Notifier uppdateras. Startade och misslyckade starter loggas under Diagnostik. Efter viloläge görs en kontroll, inte flera i följd. 60 automatiska tester passerade; bygge, signering och installation av 0.5.7.1 lyckades. Verifierat i installerade appen: Slack lades till via väljaren (förvalt, startas via `91750D7E.Slack_8she8kybcnzg4!Slack`) och kontrollen visade "Kördes". Inifrån Notifiers paket verifierat att en Store-app (Kalkylatorn) startas i sitt eget paket och att ett vanligt program (charmap) startas utan paket via explorer. Omstart av en stängd Slack i den installerade appen är ännu inte manuellt verifierad.

## Version 0.5.6 – ikoner och webbplats på kvittenskorten

Kvittenskorten liknar nu Windows aviseringspanel: programmets ikon står före programnamnet, avsändarens eller webbplatsens bild visas till vänster om texten och Chromes webbplatsrad (t.ex. lovable.dev) visas under meddelandet. Windows lyssnar-API lämnar inte ut bild eller webbplats, så appen läser aviseringens XML ur Windows egen aviseringsdatabas (`wpndatabase.db`, via en tillfällig kopia och Windows inbyggda SQLite) när kortet skapas. Chrome raderar sin bildfil strax efter visningen; finns den inte längre används webbplatsens favoritikon ur Chromes profil. Programikoner hämtas från Windows programlista (samma som Start-menyn). Bilder från webben, t.ex. Slack-avatarer, laddas inte ned – appen gör inga nätverksanrop. Bildkopior sparas i appens lokala mapp och raderas vid kvittens. 48 automatiska tester passerade; bygge, signering och installation av 0.5.6.1 lyckades. Verifierat med en lokal testavisering i Chromes format: programikon, bild och webbplats visades på kortet, och aviserings-ID i databasen motsvarade lyssnarens ID även för en verklig Chrome-avisering.

## Version 0.5.5 – dubblettfilter

Vissa avsändare postar samma avisering två gånger inom en sekund, till exempel en webbapp som är öppen i två Chrome-flikar. En ny avisering från samma app med exakt samma rubrik och text som en avisering skapad inom 10 sekunder ignoreras nu: inget ljud och inget kvittenskort. Diagnostikloggen visar raden "DUBBLETT ignorerad" med app-ID och Windows-ID. Aviseringar utan läsbar text filtreras aldrig. 39 automatiska tester passerade; bygge, signering och installation av 0.5.5.0 lyckades. Filtret är ännu inte manuellt verifierat med en verklig dubbelavisering.

## Version 0.5.4 – aviseringens text på kvittenskorten

Kvittenskorten visar nu aviseringens egen rubrik (t.ex. avsändare) i fetstil och meddelandetexten under, upp till 700 tecken; längre text visas i sin helhet som verktygstips. Överst står program och ankomsttid. Statusraden visar nedräkning till nästa ljudpåminnelse, eller att påminnelserna har slutat. Fönsterrubriken lyder "N aviseringar att kvittera". Texten sparas i inställningsfilen endast så länge kortet väntar på kvittens och skrivs aldrig till loggen. Kort skapade före 0.5.4 saknar text. 33 automatiska tester passerade; bygge, signering och installation av 0.5.4.0 lyckades. Visning med verklig avisering är ännu inte manuellt verifierad.

## Version 0.5.3 – ljudlista med ett klick

Ljudvalet i programreglerna går direkt till redigering och öppnar listan efter det första musklicket. Verifierat i installerade appen genom ett klick på dropdownpilen i en tidigare omarkerad rad. Inget ljudval ändrades under testet.

## Version 0.5.2 – ljudmarkering och tid

Kvittenskorten visar tiden sedan Windows-aviseringens skapandetid i timmar:minuter:sekunder. Räknaren uppdateras varje sekund utan att korten återskapas. Kortet får röd bakgrund, röd rubrik och texten LJUD SPELAS under dess ljuduppspelning; normal färg återställs när ljudet slutar eller stoppas. Markeringen aktiveras först när ljudutgången har startat uppspelning, inte om enheten saknas eller ljudet sammanslås med en annan avisering. Uppdatera enheter-knappens bredd har korrigerats.

## Version 0.5.1 – kompakt och i systemfältet

Allmänt ryms utan rullning i standardfönstret. Ljudknapparna är grupperade och radhöjderna växer inte längre vid upprepad layout. Kvittensfönstret anpassar höjden efter innehållet och begränsar höjden till 70 procent av skärmen vid många kort. Minimering och stängning döljer inställningsfönstret från aktivitetsfältet; appen fortsätter via sin nya högtalarikon i systemfältet. Vänsterklick öppnar inställningar, högerklick visar paus, kvittenser och Avsluta. Kvittensfönstret har ingen separat aktivitetsfältsknapp.

## Version 0.4.3 – nytt utseende

Inställningarna har fått en ljus blågrå färgskala, grupperade kort, tydlig aktivitetsstatus, större kontroller och en mer lättläst programlista. Kvittenskorten har tydligare rubriker och blå kvittensknappar. Tekniska program-ID:n finns fortsatt i diagnostiken men tar inte plats i regellistan. Funktionen, inställningsformatet och ljudreglerna är oförändrade.

## Version 0.3.2 – valbar placering

Under Allmänt finns val av hörn och skärm för kvittensaviseringar. Standard är nedre vänstra hörnet på primärskärmen. Fönstret ligger alltid över vanliga programfönster. Placeringen sparas och ändrar även öppna kvittensfönster direkt. Bygge och signering av 0.3.2.0 godkända.

## Version 0.3.1 – medföljande ljud

De sex WAV-filerna i projektets `sounds` ingår nu i installerade appen. Välj i listan **Standardljud** under Allmänt eller i **Ljudsignal** för respektive program. **Använd standardljud** följer det allmänna valet. Knappen **Välj annan WAV…** eller **Välj WAV** tillåter egna filer. Testknapparna spelar valt ljud. Medföljande ljud sparas med relativ sökväg så att valen fortsätter fungera när paketets installationskatalog ändras vid uppdatering.

Bygge, signering och installation av 0.3.1.0 lyckades; alla sex ljudfiler verifierades i publiceringsmappen.

## Version 0.3 – kvittens och påminnelser

Installerad uppdatering med **Kvittens + påminnelse** per program. Markera även **Aktiv**. Nya aviseringar får separata kort som kvitteras ett i taget. Påminnelseljud var tredje minut upphör efter 30 minuter; korten ligger kvar och överlever omstart. Öppna dolda kort via systemfältsmenyn **Aviseringar att kvittera**. Se [kvittensinstruktionerna](docs/acknowledgements.md).

27 automatiska tester passerade. Bygge och MSIX-installation av 0.3.0.0 lyckades. Verklig treminuters-/30-minutersuppspelning är ännu inte manuellt verifierad.

Pågående genomförande enligt uppdragets fasordning. **Ingen färdig notifierare eller verifierad release finns ännu.**

## Fas A

Källkoden till ett litet WinForms-ljudtest finns i `src/WindowsSoundNotifier.AudioTest`. Det listar aktiva renderingsenheter med endpoint-ID och kräver ett uttryckligt val. En 250 ms testsignal skickas via NAudio 2.2.1 / WASAPI shared mode till vald enhet. Ingen kod ändrar Windows standardutgång eller väljer reservutgång. Volymen påverkar endast testsignalens amplitud.

Bygg med .NET 10 SDK:

```powershell
./scripts/build-audio-test.ps1
./artifacts/audio-test-win-x64/WindowsSoundNotifier.AudioTest.exe
```

Publiceringen inkluderar .NET-runtime. Första bygget behöver internetåtkomst till NuGet och Microsofts runtimepaket. Själva ljudtestet använder ingen nätverkskommunikation.

1. Låt USB-headsetet vara Windows standardutgång.
2. Starta ljudtestet och välj datorhögtalarna.
3. Tryck på testsignalen och bekräfta hörbart vilken enhet som spelar.
4. Kontrollera loggens standardutgång före/efter. Upprepa med musik i headsetet.
5. Koppla bort vald enhet och kontrollera att fel visas utan reservuppspelning.

## Status

Miljöinventering 2026-11-06: projektmappen var tom. Python och Node finns i PATH. .NET SDK och winget hittades varken i PATH eller på kontrollerade standardplatser. Windows SDK hittades inte i standardkatalogen. Inga systemkomponenter, certifikat eller säkerhetsinställningar har installerats/ändrats.

Ljudtestet är byggt och kört. Användaren har bekräftat att signalen hörs. Notifieringstestet för fas B är byggt och paketerat men väntar på installation och Windows-godkännande. Systemfältsapp, regler och lagring återstår. Se docs/verification.md för exakt verifieringsstatus.

## Underlag för nästa fas

Microsoft dokumenterar att UserNotificationListener kräver manifest capability och användargodkännande; RequestAccessAsync ska anropas på UI-tråden. Återkallad behörighet måste kontrolleras med GetAccessStatus, eftersom läsning annars kan returnera tom lista. Stöd i vald paketerad desktopmodell måste fortfarande prövas praktiskt; ingen fungerande desktopintegration påstås här.

- https://learn.microsoft.com/en-us/windows/apps/develop/notifications/app-notifications/notification-listener
- https://learn.microsoft.com/en-us/uwp/api/windows.ui.notifications.management.usernotificationlistener
- https://github.com/naudio/NAudio/blob/main/Docs/WasapiOut.md
- https://learn.microsoft.com/en-us/dotnet/core/install/windows

## Uppdatering efter installationsgodkännande

.NET SDK 10.0.403 installerades med Microsofts officiella dotnet-install.ps1 i `.tools/dotnet`, utan permanent PATH-ändring. Releasebygget lyckades och en fristående Windows x64-version finns i `artifacts/audio-test-win-x64`. Fönstret har startats och visar att Windows standardutgång är Plantronics Blackwire 3220 Series. Användaren har därefter bekräftat att signalen hörs. Den fullständiga samtidiga headset-/högtalartesten återstår. Fas B har påbörjats.

SDK:ts första körning rapporterade automatisk generering av ett ASP.NET HTTPS-utvecklingscertifikat. Inget kommando för att lägga det i betrodda certifikat kördes. Detta är inget beroende för notifieraren. SDK-telemetri och framtida automatisk certifikatgenerering inaktiveras i byggskriptet.



