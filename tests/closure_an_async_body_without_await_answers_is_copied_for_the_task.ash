// expect: t0|t900|t0t900|t0t900|t0t0|t0|t7t1|t0t1t2t8t4t5t6t8t8|16|t0t101|1|6
// An async body without an await stores its value in the task and owns nothing. A closure it answers is
// copied for the task with what it captures, whether a call built it, a `let` around the task holds it or
// an arm chose it, and a value the body took apart with a match is released behind that copy.
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let mks i =
    if i % 4 == 3
    then []
    else [mk(i), mk(i + 100)]

let pr i = (mk(i), tx(i))

let ints i = [(mk(i), [i, i + 1, i + 2])]

let run t =
    match Ashes.Task.run(t) with
        | Ok(r) -> r(Unit)
        | Error(_) -> "e"

let runText t =
    match Ashes.Task.run(t) with
        | Ok(r) -> r
        | Error(_) -> "e"

let runInt t =
    match Ashes.Task.run(t) with
        | Ok(r) -> r
        | Error(_) -> -1

let recursive total xs acc =
    match xs with
        | [] -> acc
        | x :: r -> total(r)(acc + x)

let made i =
    i
    |> mk
    |> async

let given_ (st: Unit -> Str) = async(st)

let chosen i (st: Unit -> Str) =
    async(if i == 0
    then mk(i)
    else st)

let part i (st: Unit -> Str) =
    async(match mks(i) with
        | x :: _ -> x
        | [] -> st)

let read i =
    async(match pr(i) with
        | (f, s) -> f(Unit) + s)

let held i =
    (let f = mk(i)
    in async(f))

let nested i (st: Unit -> Str) =
    async(match mks(i) with
        | x :: _ ->
            if i > 0
            then x
            else mk(7)
        | [] -> st)

let recursive joined i n (acc: Str) =
    if i == n
    then acc
    else
        joined(i + 1)(n)(acc + run(async(match mks(i) with
            | x :: _ -> x
            | [] -> mk(8))))

let recursive counted i n (acc: Int) =
    if i == n
    then acc
    else
        counted(i + 1)(n)(acc + runInt(async(match mks(i) with
            | x :: _ ->
                Unit
                |> x
                |> Ashes.Text.byteLength
            | [] -> 1)))

let twice i (st: Unit -> Str) =
    async(match mks(i) with
        | _ :: y :: _ ->
            match pr(i) with
                | (f, s) ->
                    if s == "t0"
                    then f
                    else y
        | _ -> st)

let numbers i =
    async(match ints(i) with
        | (_, xs) :: _ -> xs
        | [] -> [])

let first t =
    match Ashes.Task.run(t) with
        | Ok(x :: _) -> x
        | _ -> 0

let all t =
    match Ashes.Task.run(t) with
        | Ok(xs) -> total(xs)(0)
        | _ -> 0

[0
|> made
|> run, 900
|> mk
|> given_
|> run, run(900
|> mk
|> chosen(0)) + run(900
|> mk
|> chosen(1)), run(900
|> mk
|> part(0)) + run(900
|> mk
|> part(3)), 0
|> read
|> runText, 0
|> held
|> run, run(900
|> mk
|> nested(0)) + run(900
|> mk
|> nested(1)), joined(0)(9)(""), 0
|> counted(0)(9)
|> Ashes.Text.fromInt, run(900
|> mk
|> twice(0)) + run(900
|> mk
|> twice(1)), 1
|> numbers
|> first
|> Ashes.Text.fromInt, 1
|> numbers
|> all
|> Ashes.Text.fromInt]
|> Ashes.Text.join("|")
|> Ashes.IO.print
