# Kvittens och påminnelser

Under **Program och regler**, markera både **Aktiv** och **Kvittens + påminnelse** för de önskade programmen. Befintliga regler behåller tidigare beteende tills kvittens aktiveras. Funktionen gäller nya aviseringar efter aktiveringen, inte gamla aviseringar i Windows.

Varje ny avisering får ett eget kort i ett separat fönster längst ned till vänster som standard. **Kvittera denna avisering** tar bara bort det valda kortet. Stängknappen döljer fönstret; posterna finns kvar och kan öppnas via systemfältsmenyn **Aviseringar att kvittera**. Att ta bort originalaviseringen från Windows är ingen kvittens i notifieraren.

Första ljudet spelas som vanligt. Därefter sker påminnelse var tredje minut från mottagningen (3, 6, …, 27 minuter). Från 30 minuter ges inget mer påminnelseljud men kortet ligger kvar tills det kvitteras. Varje avisering har egen tidsgräns. Datorvila eller omstart ger högst en påminnelse för missade intervall, aldrig en ljudstorm. Samtidiga ljud sammanslås enligt appens vanliga ljudbegränsning, men alla kort behålls.

Global paus, avstängd programregel eller avstängd kvittensfunktion stoppar påminnelseljuden. Redan skapade kort tas inte bort av dessa val. Tidsgränsen löper även under paus och när appen är avslutad. Okvitterade kort sparas i samma lokala JSON-fil som reglerna och återställs vid start. Utöver appnamn, app-ID, notifierings-ID och tider lagras aviseringens rubrik, text, webbplats och en bildkopia endast så länge kortet väntar på kvittens; de raderas vid kvittens och skrivs aldrig till loggen.

Kvittensfönstret är appens eget Windows-fönster, inte en kopia i Windows aviseringscenter. Det skapar inte fler Windows-aviseringar och kan därför inte orsaka en notifieringsloop.

## Verifiering

Automatiska tester täcker separat kvittens, flera samtidiga poster, dubbletter, exakta tidsgränser, missade intervall, omstart, migrering av äldre inställningar och bevarade kort efter 30 minuter. Verklig ljudpåminnelse efter tre minuter och 30 minuters körning behöver också bekräftas manuellt.


## Placering
Under Allmänt väljer du hörn och skärm för kvittensaviseringar. Standard är nedre vänstra hörnet på primärskärmen. Valet sparas och gäller även öppna kvittensfönster. Fönstret är alltid överst bland vanliga programfönster, utan att ta tangentbordsfokus när det visas. Windows säkerhetsskärm och vissa exklusiva helskärmsprogram kan visas över det. Om vald skärm kopplas bort används primärskärmen.
