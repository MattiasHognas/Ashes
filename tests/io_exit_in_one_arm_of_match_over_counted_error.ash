// exit: 1
// expect: checked ok-wanted not found
// A match over a counted `Result` whose error arm ends the program: the matched value is released
// before the exit in that arm, while the other arm keeps its own release after the match.
let recursive find (names: List(Str)) =
    match names with
        | [] -> Error("not found")
        | name :: rest ->
            if name == "wanted"
            then Ok(name)
            else find(rest)

let check (names: List(Str)) =
    (let? found = find(names)
    in Ok("ok-" + found))

let report (names: List(Str)) =
    match check(names) with
        | Ok(message) -> Ashes.IO.writeBuffered("checked " + message + " ")
        | Error(message) ->
            let _ = Ashes.IO.print(message)
            in Ashes.IO.exit(1)

let _ = report("other" :: "wanted" :: Ashes.IO.args)

match check(Ashes.IO.args) with
    | Ok(message) -> Ashes.IO.writeBuffered("checked " + message + " ")
    | Error(message) ->
        let _ = Ashes.IO.print(message)
        in Ashes.IO.exit(1)
