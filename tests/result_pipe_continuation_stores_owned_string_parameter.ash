// expect: rr|r2|r3:r3|fail
// A result-pipe continuation storing its string parameter into a fresh `Ok` while the error type
// is still unresolved: the arena cell keeps a copy of its own and the owned parameter is released.
let keep =
    Ok("r")
    |?> (given (line: Str) ->
        let printed = Ashes.IO.write(line)
        in Ok(line))
    |!> (given (failure: Str) -> failure)

let fresh =
    Ok("r" + Ashes.Text.fromInt(2))
    |?> (given (line: Str) -> Ok(line))
    |!> (given (failure: Str) -> failure)

let twice =
    Ok("r" + Ashes.Text.fromInt(3))
    |?> (given (line: Str) -> Ok(line + ":" + line))
    |!> (given (failure: Str) -> failure)

let failed =
    Error("fail")
    |?> (given (line: Str) -> Ok(line))
    |!> (given (failure: Str) -> failure)

let text result =
    match result with
        | Ok(value) -> value
        | Error(value) -> value

Ashes.IO.print(text(keep) + "|" + text(fresh) + "|" + text(twice) + "|" + text(failed))
