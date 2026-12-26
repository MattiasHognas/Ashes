// expect: 1000000 7 x3 9 5 107 1000000 1000000 12
// Members of a recursive group that call each other in tail position and hand a parameter on at
// another position than they take it, none of them annotated: a million rounds run in one frame. The
// value handed on is a pair the rounds rebuild, a pair, a text, a list, an Int and a function, called
// at one type and at several; a group of three members, one of which has a parameter the others
// lack, and a group that calls through `|>`.
let recursive build n acc =
    if n == 0
    then acc
    else build(n - 1)(n :: acc)

let recursive run xs state =
    match xs with
        | [] -> state
        | x :: rest -> known(x)(rest)(state)
and known x rest state =
    match state with
        | (m, b) -> run(rest)((x + m - x + 1, b))

let recursive walk xs kept =
    match xs with
        | [] -> kept
        | x :: rest -> step(x)(rest)(kept)
and step x rest kept =
    if x == 0
    then kept
    else walk(rest)(kept)

let recursive one n kept =
    if n == 0
    then kept
    else two(n)(n)(kept)
and two a n kept =
    if a == 0
    then kept
    else three(a)("")(n)(kept)
and three a label n kept =
    if a == 0
    then kept
    else one(n - 1)(kept)

let recursive piped n kept =
    if n == 0
    then kept
    else kept |> pipedOn(n)(n - 1)
and pipedOn x n kept =
    if x == 0
    then kept
    else kept |> piped(n)

let text n = Ashes.Text.fromInt(n)

let long = build(1000000)([])

let counted =
    match run(long)((0, "b")) with
        | (m, _) -> text(m)

let pair =
    match walk(long)((7, "p")) with
        | (n, _) -> text(n)

let list =
    match one(1000000)([9, 8]) with
        | x :: _ -> text(x)
        | [] -> "none"

let function =
    walk(long)(given (x) -> x + 100)

let pipedPair =
    match piped(1000000)((1000000, 1)) with
        | (n, _) -> text(n)

Ashes.IO.print(counted + " " + pair + " " + walk(long)("x" + text(3)) + " " + list + " " + text(one(1000000)(5)) + " " + text(function(7)) + " " + pipedPair + " " + text(one(1000000)(1000000)) + " " + text(piped(1000000)(12)))
