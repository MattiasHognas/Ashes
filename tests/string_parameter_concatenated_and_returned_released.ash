// expect: rs|rs rs! rs? xy
// A string parameter only read by an operator (concatenated into a written line) is released
// behind the result that returns it, and one both concatenated and stored stays valid.
let f (line: Str) =
    (let printed = Ashes.IO.write(line + "|")
    in Ok(line))

let g (line: Str) =
    (let kept = [line + "!", line]
    in Ok(kept))

let h (line: Str) =
    if line == "rs"
    then Ok(line + "?")
    else Ok(line)

let show r =
    match r with
        | Ok(v) -> v
        | Error(e) -> e + ""

let showList r =
    match r with
        | Ok(v) ->
            match v with
                | [] -> "none"
                | a :: rest -> a
        | Error(e) -> e + ""

Ashes.IO.print(show(f("r" + "s")) + " " + showList(g("r" + "s")) + " " + show(h("r" + "s")) + " " + show(h("x" + "y")))
