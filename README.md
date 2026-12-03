# Windows Sound Notifier

## Dela appen med en kollega

`./scripts/package-colleague-kit.ps1` bygger, signerar och packar `artifacts/kollega/WindowsSoundNotifier-<version>.zip` (`-SkipBuild` använder befintlig signerad MSIX). Zip-filen innehåller MSIX-paketet, det publika certifikatet (`Notifier-certifikat.cer`, aldrig `.pfx`), `Installera.cmd`, `installera.ps1` och `LÄS MIG.txt` med installation och första inställningar. Mallarna finns i `packaging/kollega`.

Kollegan packar upp och dubbelklickar på **Installera.cmd**. Första gången per dator frågar Windows om administratörsbehörighet; då importeras certifikatet till Betrodda personer på datorn, efter kontroll av tumavtrycket. Själva appen installeras sedan för den inloggade användaren utan administratör och startas. En ny version installeras på samma sätt, utan administratörsfråga, och inställningarna finns kvar. Certifikatet gäller till 2027-05-06; därefter behövs ett nytt certifikat och ett nytt administratörsgodkännande per dator.

Verifierat: zip för 0.5.8.4 packades upp och `installera.ps1` kördes med Windows PowerShell 5.1 på utvecklingsdatorn (certifikatet redan betrott; appen installerad och redan igång, ingen extra instans startades). Ännu inte verifierat: steg 1 med administratörsfrågan på en dator som inte litar på certifikatet.

## Version 0.6.0 – spela in möten

Ny flik **Inspelning** och menyvalet **Starta inspelning** i systemfältet. Notifier spelar in datorns ljud (det du hör, alltså de andra i mötet) och din mikrofon till en WAV-fil för transkribering. En skärminspelare med en dummyruta behövs inte längre. Filen är 16 kHz mono 16 bit, samma format som transkriberingen arbetar med, och tar cirka 115 MB per timme.

Medan inspelningen pågår ligger en mörk list överst på skärmen, även när Notifier är minimerad. Den ligger alltid överst men tar aldrig fokus från mötet. Listen visar en blinkande röd punkt, tiden och en nivåmätare var för **Datorn** och **Mikrofon** (ljud, tyst, saknas), med knapparna **■ Stoppa** och **Öppna**. Listen kan dras till en annan plats, och platsen sparas. Systemfältets ikon får en röd punkt, och dess text visar tiden.

Ljudsignaler spelas i Windows standardutgång och i aviseringshögtalaren. Det är egna toner, så de förväxlas inte med aviseringar:

- **Start**: stigande ton när inspelningen startat.
- **Slut**: fallande ton när filen är sparad.
- **Varning**: två låga pip när en ljudkälla har saknats i 10 sekunder. Inspelningen fortsätter.
- **Larm**: inspelningen har stoppat av sig själv, filen kan inte skrivas, skrivningen har hängt sig eller Notifier har kraschat. Larmet upprepas var 20:e sekund (högst 30 gånger) tills du klickar **OK** i listen.

Alla fyra kan provas med knapparna på fliken.

Så hålls inspelningen stabil:

- **Datorns ljud** tas från Windows standardutgång (både media och kommunikation), så inspelningen följer med när du byter headset eller dockar. Andra utgångar spelas inte in, eftersom virtuella ljudkort (t.ex. MSI Sound Tune, VB-Audio Cable) annars ger dubbelt ljud.
- **Mikrofonen** är Windows standardmikrofon eller en vald mikrofon, som hittas igen med namn om den får nytt ID. Den kan bytas under inspelningen, och **Ingen** spelar bara in datorns ljud.
- **Försvunna källor** öppnas igen inom några sekunder. Under tiden fylls tystnad, så att tidslinjen stämmer.
- **Två trådar**: en skriver till filen var 50:e millisekund och rör aldrig ljudenheterna, en annan öppnar och bevakar enheterna. En enhet som hänger sig, eller Windows fråga om mikrofonen, stoppar därför inte inspelningen av datorns ljud.
- **Kraschsäker fil**: filhuvudet uppdateras och skrivs till disk varannan sekund, så filen går att spela upp även om datorn stängs av eller Notifier kraschar. Vid nästa start lagas sådana filer och döps om, och larmet spelas två gånger.
- **Viloläge**: datorn går inte i viloläge under inspelningen (skärmen får släckas). Somnar den ändå hoppas tiden över, i stället för att fyllas med tystnad.

**Avsluta** med en pågående inspelning frågar först, med Nej förvalt. Ändrat beteende: när Windows stängs av eller du loggar ut sparas inspelningen och Notifier avslutas. Tidigare avbröt Notifier stängningen och lade sig i systemfältet.

Filen heter `Ljudinspelning pågår 2026-12-03 101500.wav` (starttid) medan den pågår och `Ljudinspelning 2026-12-03 113000.wav` (sluttid) när den är klar. Är namnet upptaget läggs " (2)" till. Standardmappen är `Videor\Skärminspelningar`, och en annan mapp kan väljas på fliken. mp42txt (`tools/recordings.py`) hittar nu även `.wav`, `.m4a` och `.mp3` och hoppar över filer som pågår. ID:t är sluttiden, som för skärminspelningarna.

Paketet deklarerar nu mikrofonåtkomst (`microphone`). Vid första inspelningen frågar Windows "Vill du ge Windows Sound Notifier tillgång till din mikrofon?", och du ska svara Ja. Medan frågan är öppen spelas datorns ljud redan in. Vid Nej visar fliken att mikrofonen är avstängd, och knappen **Mikrofonbehörighet i Windows** öppnar rätt inställning.

115 automatiska tester passerade (22 nya). De täcker filformatet medan filen skrivs, lagning efter krasch, namn, buffring och tidsluckor. Bygge, signering och installation av 0.6.0.1 lyckades. Verifierat på hårdvaran med ett testprogram som kör inspelningsmotorn (Plantronics Blackwire 3220):

- en testton på −80 dBFS spelades in med rätt nivå och längd,
- mikrofonen fångade tal,
- filhuvudet stämde med filens storlek, och filen döptes om till sluttiden,
- en avbruten inspelning lagades vid nästa start.

mp42txt:s `scan` och `finalize --dry-run` hittade WAV-filen, räknade ut starttiden och hoppade över filen som pågick.

Ännu inte verifierat:

- Windows mikrofonfråga i installerade appen.
- En hel inspelning från fliken med listen, systemfältets punkt och ljudsignalerna.
- Byte av headset och dockning mitt i en inspelning.
- Inspelningar på flera timmar och viloläge.
- Larmet vid hängd skrivning.

## Version 0.5.9.0 – öppna appen från kvittenskortet

Varje kvittenskort har nu knappen **↗ Öppna <app>** bredvid **Kvittera**. Den tar fram appen som aviseringen kom från: appens senast använda synliga fönster får fokus (och återställs om det är minimerat). Saknas ett synligt fönster, till exempel när Slack bara ligger i systemfältet, aktiveras appen via Windows. Fönstret hittas via appens ID för paketerade appar (Slack, Claude, ChatGPT, Telefonlänk) och via processen för Chrome och Edge. En webbläsaravisering utan öppet webbläsarfönster öppnar webbplatsen. Kortet kvitteras inte av att appen öppnas. Windows tillåter inte att man öppnar själva aviseringen (rätt kanal eller flik), bara appen. Resultatet skrivs i loggen under Diagnostik.

## Version 0.5.8.9 – reservhögtalare utan docka

Utan docka saknas standardhögtalaren (skärmen), och då hördes inga aviseringar alls. Under **Standardhögtalare** finns nu **Reservhögtalare – när standardhögtalaren saknas, t.ex. utan docka**, till exempel datorns egna högtalare. Ansluten standardhögtalare används alltid, även om reservhögtalaren också är ansluten. Saknas den spelas aviseringar i reservhögtalaren. Saknas båda, eller är reserven **Ingen**, spelas inget ljud, och aldrig i en annan högtalare. Reservhögtalaren sparas också med namn och hittas igen med nytt ID. Statusraden säger vilken som används, och loggen skriver "(reserv)" efter ljud som spelats där. Standard är **Ingen**, så tidigare inställningar beter sig som förut tills en reserv väljs. 93 automatiska tester passerade (5 nya).

## Version 0.5.8.8 – standardhögtalaren väljs igen efter dockning

Efter att datorn kopplats från dockan och anslutits igen valdes fel högtalare, och aviseringsljudet hördes inte längre i högtalaren. Orsak: Windows skapar en ljudutgång ("HD Audio Driver for Display Audio") per port i dockan/grafikkortet, inte per skärm. Notifier sparade bara utgångens ID. När skärmarna kom tillbaka på andra portar pekade det sparade ID:t på en annan skärm (här DELL U3223QE), medan HP M24 hade fått ett nytt ID.

Den valda högtalaren heter nu **Standardhögtalare** och sparas även med namn. Var tionde sekund och före varje ljud söker Notifier den bland anslutna utgångar efter namn (instansnumret som "4-" ignoreras). Har den fått ett nytt ID används och sparas det, och loggen visar "hittades igen med nytt ID". Används det sparade ID:t nu av en annan skärm spelas inget ljud där. Medan standardhögtalaren är frånkopplad visas den i listan som "inte ansluten", och inget aviseringsljud spelas (reservhögtalare finns från 0.5.8.9). Listan uppdateras automatiskt när utgångar kommer och går, och en statusrad under listan visar om högtalaren är ansluten.

Inställningar från tidigare versioner har bara ID: det sparade ID:t tolkas som standardhögtalaren, så välj rätt högtalare en gång efter uppdateringen om fel högtalare redan är vald. 88 automatiska tester passerade (5 nya).

## Version 0.5.8.7 – tips om att starta om appen

Att starta om Slacks kameraprocess räckte inte: Slack startade en ny, men kameran fungerade ändå inte. Först när Slack avslutades och startades igen fungerade kameran direkt. Raden för en apps kameraprocess (inte webbläsare eller WebView2) säger nu "hjälper inte omstart: avsluta Slack helt och starta igen", och efter **Starta om** upprepas tipset för de appar som berördes. När kamerorna är lediga och ger bild säger slutsatsen: i en app som Slack, avsluta appen helt (även i systemfältet) och starta den igen; i webbläsaren, starta om dess kameraprocess. Notifier startar inte om appen själv. 83 automatiska tester passerade (1 nytt); bygge, signering och installation av 0.5.8.7 lyckades.

## Version 0.5.8.6 – kameraprocessen i Slack och andra appar

Kamera-fliken visade bara kameraprocessen (VideoCaptureService) i webbläsare och WebView2. Electron-appar som Slack, Claude, Discord och Zoom kör kameran i en likadan process, och den kan hänga sig på samma sätt. Felsökningen läser nu kommandoraden för alla processer, utom Windows egna, och visar varje kameraprocess under **Kameraprocesser i webbläsare och appar** med appens namn och **Starta om**. Knappen heter nu **Starta om kameraprocesserna**. När kamerorna är lediga och ger bild hänvisar slutsatsen till mötets kameraprocess, i webbläsaren eller i en app som Slack, och till att mötet ska ha valt en ansluten kamera.

Bakgrund: den 27 november gick kameran inte att starta i Slack. Ingen app höll kameran enligt Windows, och FHD Camera och HP Display Camera gav bild vid provöppning. Slacks kameraprocess hade körts sedan den 23 november. Den avslutades, och Slack startade direkt en ny. Den då installerade versionen visade inte Slacks kameraprocess.

82 automatiska tester passerade (1 nytt, 1 ersatt); bygge, signering och installation av 0.5.8.6 lyckades. Ännu inte verifierat: att Kamera-fliken i installerade appen listar Slacks och Claudes kameraprocesser och att Starta om fungerar för dem.

## Version 0.5.8.5 – ljud efter uppdatering

Ett medföljande ljud som valts med **Välj annan WAV…** eller **Välj WAV** sparades med full sökväg till paketets installationsmapp, vars namn innehåller versionen (t.ex. `WindowsSoundNotifier.Local_0.5.7.1_x64__…\sounds\…`). Windows tar bort den mappen vid uppdatering, så ljudet slutade fungera: "Ljudfel (ingen reservutgång): Could not find a part of the path …". Sådana sökvägar sparas nu som `sounds\<fil>.wav` och slås upp i den installerade versionens mapp; befintliga inställningar rättas när de läses in. Egna WAV-filer utanför paketet behåller full sökväg. 81 automatiska tester passerade (3 nya); installation av 0.5.8.5 lyckades och standardljudet, som pekade på 0.5.7.1-mappen, spelades i installerade appen.

## Version 0.5.8 – felsök kameran

Ny flik **Kamera** och menyvalet **Felsök kameran** i systemfältet, för när kameran inte startar i ett möte ("Kameran är inte tillgänglig – Stäng andra appar som använder kameran"). Felsökningen:

- läser vilka appar Windows anger använder kameran just nu (samma källa som Inställningar → Sekretess → Kamera, "Används för närvarande") och erbjuder **Avsluta**. Windows kameralogg uppdateras inte alltid; på utvecklingsdatorn (Windows 11 25H2, build 26200.9974) är senaste posten från 6 november. Fliken visar därför loggens senaste registrering och säger till när en flik använder kameran men loggen saknar webbläsaren;
- läser flikarna i Chrome, Edge och Brave via UI Automation och visar flikar som använder kamera eller mikrofon, med **Visa flik** och **Stäng flik**. Chrome visar inte flikens stängknapp för UI Automation, så Ctrl+W skickas, men först när rätt flik är vald och webbläsarfönstret ligger i förgrunden;
- visar webbläsarnas kameraprocess (VideoCaptureService, även WebView2 som används av t.ex. nya Teams) med **Starta om**. Det frigör kameran utan att stänga flikar; webbläsaren startar en ny process när en flik ber om kameran;
- provöppnar varje kamera kort med exklusiv åtkomst (kameralampan tänds) och väntar upp till 5 sekunder på en bild. En kamera som används av en annan app kan godta öppningen och starta utan att ge bild (förhandsvisningen i Windows Inställningar blir grå); den visas då som upptagen. Virtuella kameror, t.ex. en telefon via Länk till Windows, provöppnas inte;
- listar möjliga appar när en kamera inte går att öppna och varken Windows eller någon flik anger vem som använder den: processer som har laddat Windows kameraproxy (mfksproxy.dll) och alltså har öppnat en kamera sedan de startade. Windows kameralogg missar ibland appar.

Inget stängs utan klick och bekräftelse. Flikrubriker visas i fliken men skrivs aldrig till loggen; loggen får appnamn, antal flikar och kamerornas status.

Bakgrund: den 27 november gick kameran inte att starta i Google Meet i Chrome. Ingen app höll kameran enligt Windows och båda kamerorna gick att öppna. Chromes kameraprocess hade körts sedan den 11 november och hade hängt sig. När den avslutades startade Chrome en ny, och kameran startade efter Försök igen i Meet.

Paketet deklarerar nu kameraåtkomst (`webcam`). Första provöppningen ger Windows fråga "Vill du ge Windows Sound Notifier tillgång till din kamera?"; provöppningen väntar då upp till två minuter på svaret. Vid Nej provöppnas inget. Läsningen av flikar kräver WPF-delen av .NET (UI Automation), så MSIX-paketet växte från 58 till 80 MB.

Paketets ikoner (aktivitetsfält, Start) ritas nu som systemfältets högtalarikon på genomskinlig bakgrund, i stället för en vit cirkel på blå ruta. Introtexten och slutsatsen på Kamera-fliken följer flikens bredd.

78 automatiska tester passerade (18 nya); bygge, signering och installation av 0.5.8.4 lyckades. Verifierat i installerade appen med Google Meet i Chrome på HP Display Camera: fliken visades som "använder kameran" (Chromes flikstatus "Kameran och mikrofonen spelar in"), 151 flikar och Chromes kameraprocess lästes, HP Display Camera visades som upptagen (startar men ger ingen bild), FHD Camera som ledig, och slutsatsen blev "Kameran är upptagen. En flik i Chrome använder den". Windows fråga om kameraåtkomst besvarades med Ja. Ännu inte verifierat: knapparna Visa flik, Stäng flik, Avsluta och Starta om i appen.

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



