// expect: ab!x|abq|n=3|E:cd!|ok
// Result pipes into named continuations lower as matches over the piped value: a continuation that
// returns its argument, wraps it, or measures it, and an error mapped after it, each leave a result
// whose text is still intact when it is read after the piped owned values were released and more
// strings were built.
let recursive find n dir =
    if n == 0
    then
        if dir == "ab"
        then Ok(dir + "!")
        else Error(dir + "!")
    else find(n - 1)(dir + "x")

let wrap (s: Str) = Ok(s + "x")

let echo (s: Str) = s

let keep (s: Str) = Ok(s)

let size (s: Str) = Ashes.Text.byteLength(s)

let tag (e: Str) = "E:" + e

let recursive noise n acc =
    if n == 0
    then acc
    else noise(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive count xs =
    match xs with
        | [] -> 0
        | _ :: rest -> 1 + count(rest)

let show r =
    match r with
        | Ok(v) -> v
        | Error(e) -> e

let a =
    "ab"
    |> find(0)
    |?> wrap

let b =
    Ok("ab" + "q")
    |?> keep
    |?> echo

let c =
    "ab"
    |> find(0)
    |?> size

let d =
    "cd"
    |> find(0)
    |?> echo
    |!> tag

let e =
    "ab"
    |> find(0)
    |?> echo
    |!> tag

let filler =
    []
    |> noise(1000)
    |> count

let cText =
    match c with
        | Ok(n) -> "n=" + Ashes.Text.fromInt(n + filler - filler)
        | Error(m) -> m

let eText =
    match e with
        | Ok(_) -> "ok"
        | Error(m) -> m

Ashes.IO.print(show(a) + "|" + show(b) + "|" + cText + "|" + show(d) + "|" + eText)
