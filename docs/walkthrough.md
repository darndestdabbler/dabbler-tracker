# Walk-through: from an application with no documents to finished changes

You bring in a small application that has nothing written down, check what was
read from it, and take a bug, a new requirement and another bug from the form
where people submit them to Done. One test round fails on the way. You play
every part yourself: PM, the person who is asked, and tester.

dabbler runs it, in four sessions. An engine runs the commands and builds the
changes, and asks you before each step that is yours. A form beside it says what
to do and what you should see at every step, and takes your **Pass** or
**Fail**. This page only gets you to the first session.

1. [What you need](#1-what-you-need)
2. [Start Tracker](#2-start-tracker)
3. [Make a repository, and a dabbler project in it](#3-make-a-repository-and-a-dabbler-project-in-it)
4. [Copy the kit in](#4-copy-the-kit-in)
5. [Open the form](#5-open-the-form)
6. [Start the first session](#6-start-the-first-session)
7. [Send the form back](#7-send-the-form-back)

The application is the sample in `samples/csv-parser`: a command-line program
that reads people from a CSV file and prints them. It has three defects:

| Defect | How it comes to light |
|--------|-----------------------|
| A row with an invalid date is skipped without a word, and a test expects that | Session 1: it was read as intended, and you say that it is not |
| A quoted field that holds a comma is split | Session 1: you report it |
| A blank line at the end makes the whole file fail | Session 3: you report it |

## 1. What you need

- What the [README](../README.md#podman-compose-path) asks for: Podman, and
  `docker/.env` with a password. Build the stack once, because the first build
  takes long, and [apply the Api's migration to its
  database](../README.md#the-compose-stacks-database).
- PowerShell 7, git and the .NET 10 SDK.
- VS Code with the dabbler extension, and the CLI of an AI engine, signed in.
  `dabbler` is then on the `PATH` of a VS Code terminal.
- What dabbler needs to have a session reviewed by another provider than the
  engine's, such as `DABBLER_OPENAI_API_KEY` or `DABBLER_GEMINI_API_KEY`.
- `DABBLER_ANTHROPIC_API_KEY`, set in the terminal where you start the stack.
  Tracker drafts a form with it in session 3.

## 2. Start Tracker

In the root of this repository:

```powershell
podman compose -f docker/docker-compose.infra.yml up -d --wait
podman compose -f docker/docker-compose.app.yml up -d --wait
```

Open <http://localhost:5010>, ask for a sign-in link for `admin@local.test`, and
take the code from the mail in Mailpit, <http://localhost:8025>.

## 3. Make a repository, and a dabbler project in it

dabbler pushes at the end of each session, so it needs a remote repository. It
has to be **empty**, without a README or a licence. Take one of these:

- **On a host,** such as GitHub: make an empty repository there, and use its
  address below.
- **On your own disk:** a bare folder will do.

  ```powershell
  git init --bare "$HOME\csv-walkthrough.git"
  ```

Then start a dabbler project for it, in a new folder outside this repository:

```powershell
New-Item -ItemType Directory "$HOME\csv-walkthrough"
dabbler bootstrap --project-dir "$HOME\csv-walkthrough" --remote "$HOME\csv-walkthrough.git"
```

With a repository on a host, its address goes after `--remote`.

If a line says that the next `session start` would refuse, do what it says
first: it is about the models that dabbler is set to use.

## 4. Copy the kit in

In the root of this repository:

```powershell
./scripts/walkthrough-reset.ps1 "$HOME\csv-walkthrough"
```

This copies the application and the walk-through's kit into the project, and
commits them. The kit's four sessions replace the two that dabbler starts a
project with.

## 5. Open the form

1. Copy the form out of the project:

   ```powershell
   Copy-Item "$HOME\csv-walkthrough\walkthrough.form.json" "$HOME\my-walkthrough.form.json"
   ```

   Keep your copy outside the project, and save it there. A file that changes in
   the project while dabbler works makes it refuse the engine's report.
2. Open <https://formapp.darndestdabbler.org/>, choose **Open Form**, and choose
   your copy.

Chrome and Edge save into the file that you opened. Firefox and Safari download
a new file each time you save: go on with the latest.

## 6. Start the first session

Open the folder `csv-walkthrough` in VS Code, and choose **Start Session** on it
in the Work Explorer. That is step 1.1 of the form, and the form has the rest.

You can stop at any time. The sessions keep where you are, and every command can
be run again: it changes nothing that is done already.

## 7. Send the form back

Send it also when you did not get to the end, because that is worth knowing. A
step without an answer says that you did not reach it.

1. Choose **Mark Feedback as Complete**, which saves the form.
2. Read your notes once more, and take out what others should not see.
3. Send the file to the person who gave you Tracker, or attach it to a new issue
   of [dabbler-tracker](https://github.com/darndestdabbler/dabbler-tracker/issues).

## What this proves

The MVP is proven when one real requirement and one real bug each go from intake
through Clarify, Develop and Verify to Done, with at least one failed test round
that goes back to Develop ([solution plan,
§12](planning/solution-plan.md#12-increments)). In this walk-through, the
requirement is the JSON output, and the bug is the quoted field. Their timelines
are the record.

## Afterwards

The form ends with what to clear up in Tracker. The folder and the remote
repository can be deleted. For another walk-through, use new ones: that makes a
new project in Tracker too.

To stop the stack, in the root of this repository:

```powershell
podman compose -f docker/docker-compose.app.yml stop
podman compose -f docker/docker-compose.infra.yml stop
```
