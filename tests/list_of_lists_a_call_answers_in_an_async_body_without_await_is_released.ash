// expect: t0,t1|t3|t1,t2|2|t0,t1,t9|t0,t1/t100,t101|2|f0;f1:f2|t0+t1
// An async body without an await is a completed task and owns no reference-counted value: it asks the
// functions it calls for a value in the arena. A list of lists of texts, of pairs or of a type with such
// fields is answered that way too, whether the body hands on a part of it, reads it or answers it whole.
type Job =
    | Name(Str)
    | Both(Str, List(Str))

let tx i = "t" + Ashes.Text.fromInt(i)

let mk i = [tx(i), tx(i + 1)]

let mks i =
    if i % 4 == 3
    then []
    else [mk(i), mk(i + 100)]

let jobs i =
    [[Name("f" + Ashes.Text.fromInt(i)), Name("f1")], [i
    |> mk
    |> Both("f2")]]

let pairs i = [[(tx(i), mk(i + 1))], []]

let show v = Ashes.Text.join(",")(v)

let name j =
    match j with
        | Name(s) -> s
        | Both(s, _) -> s

let run t =
    match Ashes.Task.run(t) with
        | Ok(r) -> show(r)
        | Error(_) -> "e"

let recursive len xs =
    match xs with
        | [] -> 0
        | _ :: r -> 1 + len(r)

let part i (st: List(Str)) =
    async(match mks(i) with
        | x :: _ -> x
        | [] -> st)

let nested i (st: List(Str)) =
    async(match mks(i) with
        | x :: _ ->
            match mks(i + 1) with
                | y :: _ -> y
                | [] -> x
        | [] -> st)

let read i =
    async(match mks(i) with
        | x :: _ -> len(x)
        | [] -> 0)

let onto i (st: List(Str)) =
    async(match mks(i) with
        | x :: _ -> show(x) :: st
        | [] -> st)

let whole i =
    i
    |> mks
    |> async

let ofJobs i =
    i
    |> jobs
    |> async

let ofPairs i =
    async(match pairs(i) with
        | ps :: _ -> ps
        | [] -> [])

let shownRead t =
    match Ashes.Task.run(t) with
        | Ok(n) -> Ashes.Text.fromInt(n)
        | Error(_) -> "e"

let shownWhole t =
    match Ashes.Task.run(t) with
        | Ok(xs) ->
            xs
            |> Ashes.Collection.List.map(show)
            |> Ashes.Text.join("/")
        | Error(_) -> "e"

let shownJobs t =
    match Ashes.Task.run(t) with
        | Ok(xs) ->
            xs
            |> Ashes.Collection.List.map(given (js) ->
                js
                |> Ashes.Collection.List.map(name)
                |> Ashes.Text.join(";"))
            |> Ashes.Text.join(":")
        | Error(_) -> "e"

let shownPairs t =
    match Ashes.Task.run(t) with
        | Ok((s, h :: _) :: _) -> s + "+" + h
        | _ -> "e"

[[tx(9)]
|> part(0)
|> run, [tx(3)]
|> part(3)
|> run, [tx(9)]
|> nested(0)
|> run, 1
|> read
|> shownRead, [tx(9)]
|> onto(0)
|> run, 0
|> whole
|> shownWhole, 0
|> read
|> shownRead, 0
|> ofJobs
|> shownJobs, 0
|> ofPairs
|> shownPairs]
|> Ashes.Text.join("|")
|> Ashes.IO.print
