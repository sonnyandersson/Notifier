# Verifiering

## Uppdatering 0.3.0.0

- Fas B praktiskt verifierad i paket 0.1.2: behörighet Allowed, NotificationChanged Added och NY-post för lokal Windows-testavisering med rätt app-ID. Nio befintliga aviseringar etablerade utgångsläget utan nya händelser.
- Version 0.3.0.0 byggd, signerad med samma godkända certifikat och installerad.
- 27 automatiska tester passerade, varav 13 nya kontroller för kvittens, schemaläggning, lagring och migrering. Testerna använder kontrollerade tider och verifierar 30-minutersgränsen utan att vänta 30 minuter.
- Ny kvittensfunktion kräver manuell verifiering av kortens verkliga beteende och upprepad ljuduppspelning på datorn. Ingen sådan långtidsverifiering påstås.
- Tidigare fasanteckningar nedan är historiska och avser respektive testversion.

## Fas A

- .NET SDK 10.0.403 installerat lokalt efter uttryckligt godkännande.
- Fristående x64-ljudtest: bygge godkänt, fönster startat.
- Standardutgång observerad: Plantronics Blackwire 3220 Series.
- Användaren bekräftade "hörs" efter instruktion att välja datorhögtalare och spela test.
- Loggens standardutgång efter uppspelning har inte lästs tillbaka av agenten. Samtidig musik/samtal och frånkoppling återstår.

## Fas B

- WinForms .NET 10 med Windows SDK-projektion: kompilerar.
- Självförsörjande x64-publicering: klar.
- MSIX skapad och manifest validerat av Microsoft MakeAppx 10.0.28000.2957.
- MSIX signerad med lokalt filbaserat kodsigneringscertifikat.
- Certifikatets SHA-1-tumavtryck: `4A76D08A04A1E866086D1C164A9711EF6EE99EAE`.
- Efter uttryckligt användargodkännande importerades exakt angivet certifikat i LocalMachine/TrustedPeople via Windows administratörsgodkännande.
- Paketet är installerat: `WindowsSoundNotifier.Local_0.1.0.0_x64__k7k1x9jrznyrg`.
- Installerad app startad via AppsFolder. Testfönstret visar korrekt paketidentitet.
- Väntar på att användaren själv klickar behörighetsknappen och godkänner Windows notifieringsåtkomst.
- Notifieringsåtkomst, NotificationChanged och verklig avisering: **ej verifierade**.
- Om NotificationChanged kastar fel loggas det; testet försöker då synkronisera via dokumenterade GetNotificationsAsync varannan sekund. Kortlivade aviseringar mellan avläsningar kan missas. Detta är inte likvärdigt med verifierad händelseleverans.
- Uppdateringar med samma app-ID, notifierings-ID och skapandetid ger ingen ny post. API:t har bara Added/Removed; ändrat meddelandeinnehåll läses inte för att klassificera uppdateringar.

## Nästa test

Efter separat godkännande: importera endast det angivna certifikatet i LocalMachine/TrustedPeople och installera MSIX. Windows kan kräva administratör för certifikatet. Inga rotcertifikat eller Developer Mode ska ändras.

Starta Windows Sound Notifier Test från Start, klicka Begär Windows-behörighet och godkänn själv Windows-dialogen. Skapa sedan en riktig Windows-avisering (exempelvis Slack med Windows Action Center), kontrollera NY-post med rätt app-ID, och ta bort aviseringen för att kontrollera BORTTAGEN. Befintliga poster ska bara märkas UTGÅNGSLÄGE.

Avinstallera testpaketet med `Get-AppxPackage -Name WindowsSoundNotifier.Local | Remove-AppxPackage`. Det betrodda utvecklingscertifikatet kan därefter tas bort via certlm.msc → Betrodda personer, efter kontroll av exakt tumavtryck. Den privata signeringsnyckeln finns endast i `.tools/signing/local.pfx`; dela inte filen.

## Officiellt underlag

- https://learn.microsoft.com/en-us/windows/apps/develop/notifications/app-notifications/notification-listener
- https://learn.microsoft.com/en-us/uwp/api/windows.ui.notifications.management.usernotificationlistener
- https://learn.microsoft.com/en-us/windows/apps/dev-tools/winapp-cli/security
- https://learn.microsoft.com/en-us/windows/msix/package/create-certificate-package-signing

Fas C och produktens slutliga acceptanstester återstår tills fas B är praktiskt verifierad.
