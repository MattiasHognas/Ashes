// expect: used!t900/t903#t0/t3#t2 | t0/t3#t1/t2#t2#t900/t903 | t0/t3#t1/t2#t2#t3/t6 | t0/t3#t1/t2#t2#t3/t6 | t0/t3#t1/t2#t2#t3/t6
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
    | Fn(Str, Unit -> Str)
    | Ls(List(Str), Int -> Str)
    | Plain(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    match i % 3 with
        | 0 ->
            i + 3
            |> tx
            |> cl
            |> Fn(tx(i))
        | 1 ->
            Ls([tx(i)])(given (k: Int) -> tx(k + i))
        | _ ->
            i
            |> tx
            |> Plain

let show v =
    match v with
        | Fn(s, f) -> s + "/" + f(Unit)
        | Ls(js, g) -> Ashes.Text.join(",")(js) + "/" + g(1)
        | Plain(s) -> s

let mks i =
    if i % 4 == 3
    then []
    else [mk(i), mk(i + 100)]

let recursive loop i n st =
    if i == n
    then st
    else
        let q =
            match mks(i) with
                | x :: _ -> x
                | [] -> st
        in
            let recursive inner j a =
                if j == 2
                then a
                else
                    inner(j + 1)(if j == 0
                    then q
                    else a)
            in
                st
                |> inner(i % 2)
                |> loop(i + 1)(n)

let pick xs st =
    match xs with
        | x :: _ -> x
        | [] -> st

let picked i =
    (let st = mk(900)
    in
        pick(mks(i))(st))

let captured i =
    match mks(i) with
        | x :: _ ->
            let g =
                given (k: Int) -> x
            in g(i)
        | [] -> mk(i)

let counted i =
    match mks(i) with
        | x :: _ ->
            let recursive go k =
                if k == 0
                then x
                else go(k - 1)
            in go(i)
        | [] -> mk(i)

let same x =
    match x with
        | Plain(s) ->
            if Ashes.Text.byteLength(s) > 9
            then Plain("long")
            else x
        | o -> o

let passed i =
    match mks(i) with
        | x :: _ -> same(x)
        | [] -> mk(i)

let row f =
    Ashes.Text.join("#")([0
    |> f
    |> show, 1
    |> f
    |> show, 2
    |> f
    |> show, 3
    |> f
    |> show])

let recursive burn n acc =
    if n == 0
    then acc
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let kept =
    [900
    |> mk
    |> loop(0)(0), 900
    |> mk
    |> loop(0)(1), 900
    |> mk
    |> loop(0)(3)]

let noise =
    []
    |> burn(500)
    |> Ashes.Collection.List.length

let loops =
    Ashes.Text.join("#")(Ashes.Collection.List.map(show)(kept)) + (if noise == 500
    then ""
    else "?")

[usedThunk(Unit) + loops, row(picked), row(captured), row(counted), row(passed)]
|> Ashes.Text.join(" | ")
|> Ashes.IO.print
