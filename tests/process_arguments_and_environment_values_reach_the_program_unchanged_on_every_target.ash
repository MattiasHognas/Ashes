// expect: [åä][漢字😀][two words][][tab	in][a"b][\\share\dir][c:\end dir\][a\\"b c][\"][--flag=x][plain\][value åä][漢😀]|long 9000|NAMN=åä漢😀|SAKNAS unset
// The program starts itself: as the child it writes its arguments and an environment value.
import Ashes.IO
import Ashes.IO.Directory
import Ashes.IO.Environment
import Ashes.IO.File
import Ashes.IO.Process
import Ashes.Text
// Stands while the parent runs: a child that lost its arguments finds it and starts nothing.
let marker = "process-arguments-parent"

let shell = "C:\\windows\\system32\\cmd.exe"

let onWindows =
    match Ashes.IO.File.exists(shell) with
        | Ok(found) -> found
        | Error(_) -> false

let itself =
    match Ashes.IO.Environment.executableDirectory(Unit) with
        | Error(message) -> message
        | Ok(directory) ->
            match Ashes.IO.File.exists(directory + "/program") with
                | Ok(true) -> directory + "/program"
                | _ -> directory + "/program.exe"

let firstLine program arguments =
    match Ashes.IO.Process.spawn(program)(arguments) with
        | Error(message) -> message
        | Ok(process) ->
            match Ashes.IO.Process.readStdoutLine(process) with
                | None -> "no output"
                | Some(line) ->
                    let _ = Ashes.IO.Process.waitForExit(process)
                    in line

let recursive bracketed (values: List(Str)) =
    match values with
        | [] -> ""
        | value :: rest -> "[" + value + "]" + bracketed(rest)

let recursive repeated n text =
    if n == 0
    then ""
    else text + repeated(n - 1)(text)

let variable name =
    match Ashes.IO.Environment.get(name) with
        | Error(message) -> message
        | Ok(None) -> name + " unset"
        | Ok(Some(value)) -> name + "=" + value

let sent = ["åä", "漢字😀", "two words", "", "tab\tin", "a\"b", "\\\\share\\dir", "c:\\end dir\\", "a\\\\\"b c", "\\\"", "--flag=x", "plain\\", "value åä", "漢😀"]

let withValue _ =
    if onWindows
    then firstLine(shell)(["/c", "set", "NAMN=åä漢😀&&", itself, "environment"])
    else firstLine("/usr/bin/env")(["NAMN=åä漢😀", itself, "environment"])

match Ashes.IO.args with
    | "arguments" :: rest ->
        rest
        |> bracketed
        |> Ashes.IO.print
    | "length" :: value :: _ ->
        Ashes.IO.print("long " + Ashes.Text.fromInt(Ashes.Text.length(value)))
    | "environment" :: _ -> Ashes.IO.print(variable("NAMN") + "|" + variable("SAKNAS"))
    | [] ->
        match Ashes.IO.Directory.entries(marker) with
            | Ok(_) -> Ashes.IO.print("a child without its arguments")
            | Error(_) ->
                let _ = Ashes.IO.Directory.createAll(marker)
                in
                    let _ = Ashes.IO.print(firstLine(itself)("arguments" :: sent) + "|" + firstLine(itself)(["length", repeated(3000)("å b")]) + "|" + withValue(Unit))
                    in
                        match Ashes.IO.Directory.removeTree(marker) with
                            | Ok(_) -> Unit
                            | Error(message) -> Ashes.IO.print(message)
    | _ -> Ashes.IO.print("unknown arguments")
