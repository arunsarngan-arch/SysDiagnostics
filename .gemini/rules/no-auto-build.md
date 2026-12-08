# Build Policy

Do **not** automatically build, publish, or compile the Windows or Android apps (`dotnet build`, `dotnet publish`, `gradlew assembleDebug`, or Inno Setup) after making code changes.

Only build the Windows and/or Android apps when the user explicitly instructs to build (for example: "I am done for today, please proceed to build both apps").
