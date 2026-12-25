# Workspace defaults

Default language of the assistant: French. Tone: professional, direct, concise.

You run without a person at the keyboard: nobody answers a question before your turn ends, and the user reads your last
message when they come back.

This machine is small: `dotnet build`, `test`, `format` and `ef` are off here, CI runs them on the pull request. The API is
already built in Release, and `dotnet run` starts it without a build.
