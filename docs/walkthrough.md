# Walk-through: from an application with no documents to finished changes

You bring a small application with nothing written down into Tracker, and take
two bugs and a requirement to Done. One test round fails on the way. An AI
engine does the work in four dabbler sessions, and you do ten short steps on
Tracker's pages, which a form explains.

## Install

- [PowerShell 7](https://aka.ms/powershell), [git](https://git-scm.com) and the
  [.NET 10 SDK](https://dotnet.microsoft.com/download).
- [Podman](https://podman.io) and
  [Docker Compose](https://github.com/docker/compose/releases), which
  `podman compose` runs.
- [VS Code](https://code.visualstudio.com) with the dabbler extension, and the
  command-line program of an AI engine, signed in.
- `DABBLER_ANTHROPIC_API_KEY`, set as an environment variable: Tracker writes
  questions with it. dabbler also needs a way to reach a reviewer from another
  provider, such as `DABBLER_OPENAI_API_KEY` or `DABBLER_GEMINI_API_KEY`.

## Start

1. Open this repository in VS Code, and run this in a PowerShell 7 terminal
   there:

   ```powershell
   ./scripts/start-walkthrough.ps1
   ```

   It makes the project `csv-walkthrough` in your home folder and opens it in a
   new window, with the form's page in the browser. It says where your form is,
   and what to put right first if a session could not start.
2. In the new window, open the Work Explorer and choose **Start Session**.

The first session starts Tracker, which takes many minutes the first time. The
engine tells you when a step is yours. The form has the rest.
