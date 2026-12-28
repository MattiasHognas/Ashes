// expect: used! p /t0|p /t0|p /t6|/t2|/t2|/t0|p p /t0 /t1 /t6 p|q /t0|p /t1|/t0 /t6|/t5
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type Hold =
    | Ls(List(Str), Int -> Str)
    | Plain(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let ls i =
    if i % 5 == 4
    then []
    else [tx(i), tx(i + 1)]

let show v =
    match v with
        | Ls(js, g) -> Ashes.Text.join(",")(js) + "/" + g(1)
        | Plain(s) -> s

let recursive ping i n st acc =
    if i >= n
    then st :: acc
    else
        match ls(i) with
            | s :: js ->
                let a =
                    let x =
                        Ls(js)(given (k: Int) -> s)
                    in
                        match x with
                            | Ls(_, g) -> Ls([])(g)
                            | Plain(p) ->
                                Ls([p])(given (k: Int) -> p)
                in pong(i + 1)(n)(a)(st :: acc)
            | [] -> pong(i + 1)(n)(st)(st :: acc)
and pong i n st acc =
    if i >= n
    then st :: acc
    else ping(i + 1)(n)(st)(acc)

let recursive latest i n st =
    if i >= n
    then st
    else
        match ls(i) with
            | s :: js ->
                let a =
                    let x =
                        Ls(js)(given (k: Int) -> s)
                    in
                        match x with
                            | Ls(_, g) -> Ls([])(g)
                            | o -> o
                in latest(i + 1)(n)(a)
            | [] -> latest(i + 1)(n)(st)

let recursive shifted i n st last =
    if i >= n
    then [st, last]
    else
        match ls(i) with
            | s :: js ->
                let a =
                    let x =
                        Ls(js)(given (k: Int) -> s)
                    in
                        match x with
                            | Ls(_, g) -> Ls([])(g)
                            | o -> o
                in shifted(i + 1)(n)(a)(st)
            | [] -> shifted(i + 1)(n)(st)(last)

let all vs =
    vs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("|")

let each f =
    [0, 1, 2, 7]
    |> Ashes.Collection.List.map(f)
    |> Ashes.Text.join(" ")

Ashes.IO.print(usedThunk(Unit) + " " + each(given (n) ->
    []
    |> ping(0)(n)(Plain("p"))
    |> all) + " " + each(given (n) ->
    Plain("p")
    |> latest(0)(n)
    |> show) + " " + each(given (n) ->
    Plain("q")
    |> shifted(0)(n)(Plain("p"))
    |> all))
