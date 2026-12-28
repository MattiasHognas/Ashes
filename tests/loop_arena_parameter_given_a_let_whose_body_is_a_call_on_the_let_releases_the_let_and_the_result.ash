// expect: t902;t902;t903 t902;t902;t903 t902;t902;t903 t902;t902;t903 | t0 t0 t0;t1 t0;n | t3 t3 t3;t4 t3;n | t297 t297 t297;t298 t297;n
// A loop hands its parameter, which stays in the arena, a let whose body is a call on the bound
// value (`loop(i + 1)(n)(let y = part(mk(i)) in rest(y))`), on a back edge that copies its
// successors over an amortized reset. The body's result is given a reference of its own, or
// copied, because `y` is released behind it; that owned value and the reference of `y` handed to
// `rest` were both left behind at every such round. Covered: one let and two, a callee returning
// its argument's tail, its argument, or a new list over a part of it; 0, 1, 4 and 300 rounds.
type R =
    | Name(Str)
    | Jobs(List(Str))

let tx i = "t" + Ashes.Text.fromInt(i)

let mk i =
    [i
    |> tx
    |> Name, Jobs([tx(i)]), i + 1
    |> tx
    |> Name]

let sr r =
    match r with
        | Name(s) -> s
        | Jobs(js) -> Ashes.Text.join(",")(js)

let part (x: List(R)) =
    match x with
        | Jobs(js) :: _ -> [Jobs(js)]
        | h :: _ -> [h, h]
        | [] -> []

let rest (x: List(R)) =
    match x with
        | _ :: t -> t
        | [] -> []

let same (x: List(R)) = x

let fresh (x: List(R)) =
    match x with
        | h :: _ -> [h, Name("n")]
        | [] -> []

let recursive oneLet i n st =
    if i == n
    then st
    else
        if i % 3 == 0
        then
            oneLet(i + 1)(n)(let y =
                i
                |> mk
                |> part
            in rest(y))
        else oneLet(i + 1)(n)(st)

let recursive twoLets i n st =
    if i == n
    then st
    else
        if i % 3 == 0
        then
            twoLets(i + 1)(n)(let x = mk(i)
            in
                let y = part(x)
                in rest(y))
        else twoLets(i + 1)(n)(st)

let recursive whole i n st =
    if i == n
    then st
    else
        if i % 3 == 0
        then
            whole(i + 1)(n)(let y =
                i
                |> mk
                |> rest
            in same(y))
        else whole(i + 1)(n)(st)

let recursive built i n st =
    if i == n
    then st
    else
        if i % 3 == 0
        then
            built(i + 1)(n)(let x = mk(i)
            in
                let y = rest(x)
                in fresh(y))
        else built(i + 1)(n)(st)

let show (rs: List(R)) =
    rs
    |> Ashes.Collection.List.map(sr)
    |> Ashes.Text.join(";")

let row (n: Int) =
    show(902
    |> mk
    |> oneLet(0)(n)) + " " + show(902
    |> mk
    |> twoLets(0)(n)) + " " + show(902
    |> mk
    |> whole(0)(n)) + " " + show(902
    |> mk
    |> built(0)(n))

Ashes.IO.print(row(0) + " | " + row(1) + " | " + row(4) + " | " + row(300))
