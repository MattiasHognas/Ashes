// expect: used! c2,3;#1000#c2,3;||m1..;#1000#m1..;|c2,3;m1.1.;#1000#c2,3;m1.1.;|c2,3;+1+2,3/#1000#c2,3;+1+2,3/|c2,3;+1+2,3/#1000#c2,3;+1+2,3/|2500|5006
// A call takes a list no name holds and returns a value the arena keeps, since a type in it has a
// function field: a list, a constructor or a tuple of cells over the list's tail and head. The caller
// released the list's own cells after the call while a returned cell still read them (a crash). It is
// kept whole until the result is used up. In loops that read and that collect the results, 1,000
// rounds, read before and after 1,000 allocations.
// Beside a stored declining thunk.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | t :: _ -> t
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

type R =
    | Jobs(List(Str))
    | Two(Str, List(Str))

type H =
    | Cell(List(Str))
    | Mix(Str, List(Str), List(R))
    | Fn(Int -> Int)

type All =
    | All(List(H), List(Str), List(R))

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let swap r =
    match r with
        | Jobs(js) -> Two("s")(js)
        | Two(s, js) -> Jobs(js)

let mix r n =
    match r with
        | Jobs(js) -> Two(Ashes.Text.fromInt(n) + "m")(js)
        | Two(s, js) ->
            if n % 3 == 0
            then Two(s + "+")(js)
            else
                []
                |> churn(2)
                |> Jobs

let join = Ashes.Text.join(",")

let showR r =
    match r with
        | Jobs(js) -> join(js)
        | Two(s, js) -> s + ":" + join(js)

let recursive showRs rs s =
    match rs with
        | [] -> s
        | r :: rest -> showRs(rest)(s + showR(r) + "/")

let showH h =
    match h with
        | Cell(js) -> "c" + join(js)
        | Mix(s, js, rs) -> "m" + s + "." + join(js) + "." + showRs(rs)("")
        | Fn(f) ->
            1
            |> f
            |> Ashes.Text.fromInt

let recursive showHs hs s =
    match hs with
        | [] -> s
        | h :: rest -> showHs(rest)(s + showH(h) + ";")

let showAll a =
    match a with
        | All(hs, ts, rs) -> showHs(hs)("") + "+" + join(ts) + "+" + showRs(rs)("")

let showT t =
    match t with
        | (hs, ts, rs) -> showHs(hs)("") + "+" + join(ts) + "+" + showRs(rs)("")

let size u =
    []
    |> churn(1000)
    |> Ashes.Collection.List.length

let twice show v =
    (let one = show(v)
    in
        one + "#" + Ashes.Text.fromInt(size(0)) + "#" + show(v))

let tailCell c =
    match c with
        | [] -> []
        | x :: rest -> [Cell(rest)]

let headCell c =
    match c with
        | [] -> []
        | x :: rest -> [Mix(x)([])([])]

let both c =
    match c with
        | [] -> []
        | x :: rest -> [Cell(rest), Mix(x)([x])([])]

let fields c =
    match c with
        | [] -> All([])([])([])
        | x :: rest -> All([Cell(rest)])([x])([Jobs(rest)])

let parts c =
    match c with
        | [] -> ([], [""], [Jobs([])])
        | x :: rest -> ([Cell(rest)], [x], [Jobs(rest)])

let recursive read k acc =
    if k == 0
    then acc
    else
        read(k - 1)(acc + Ashes.Text.byteLength(showHs([]
        |> churn(k % 4)
        |> tailCell)("")))

let recursive collect k acc =
    if k == 0
    then acc
    else
        collect(k - 1)(match []
        |> churn(k % 4)
        |> tailCell with
            | [] -> acc
            | h :: _ -> h :: acc)

let hs v = showHs(v)("")

Ashes.IO.print(usedThunk(Unit) + " " + twice(hs)([]
|> churn(3)
|> tailCell) + "|" + hs(tailCell([])) + "|" + twice(hs)([]
|> churn(2)
|> headCell) + "|" + twice(hs)([]
|> churn(3)
|> both) + "|" + twice(showAll)([]
|> churn(3)
|> fields) + "|" + twice(showT)([]
|> churn(3)
|> parts) + "|" + Ashes.Text.fromInt(read(1000)(0)) + "|" + Ashes.Text.fromInt([]
|> collect(1000)
|> twice(hs)
|> Ashes.Text.byteLength))
