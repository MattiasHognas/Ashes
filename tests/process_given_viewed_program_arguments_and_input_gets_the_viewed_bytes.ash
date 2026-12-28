// expect: arg7:line7
// skip-on: win-x64
// The program, its last argument and the text written to its input are views of other texts' bytes.
import Ashes.IO
import Ashes.IO.Process
import Ashes.Text
let tail (whole: Str) use =
    match Ashes.Text.unconsText(whole) with
        | None -> "empty"
        | Some((_, rest)) -> use(rest)

let talk (program: Str) (argument: Str) (input: Str) =
    match Ashes.IO.Process.spawn(program)(["-c", "read x; echo $0:$x", argument]) with
        | Error(msg) -> msg
        | Ok(proc) ->
            let _ = Ashes.IO.Process.writeStdin(proc)(input)
            in
                match Ashes.IO.Process.readStdoutLine(proc) with
                    | None -> "no output"
                    | Some(line) ->
                        let _ = Ashes.IO.Process.waitForExit(proc)
                        in line

let run (n: Int) =
    tail("x/bin/s" + (if n == 7
    then "h"
    else "x"))(given (program: Str) ->
        tail("xarg" + Ashes.Text.fromInt(n))(given (argument: Str) ->
            tail("xline" + Ashes.Text.fromInt(n) + "\n")(given (input: Str) -> talk(program)(argument)(input))))

7
|> run
|> Ashes.IO.print
