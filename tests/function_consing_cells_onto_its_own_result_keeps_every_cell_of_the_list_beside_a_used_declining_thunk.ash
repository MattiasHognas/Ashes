// expect: used! 15 24 12 33 18 6 18 9 2000 42
// Functions that put cells in front of their own result: one closure, and two or three cells of a
// type that may hold a function, some with a constant in them, chosen by a branch or bound first.
// The result was released by the slot keeping it after the copy had moved it, and a cell on the
// counted heap was built over a constant one in the arena (two crashes). The lists are read
// again after other work.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type R =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Str))
    | Fn(Int -> Int)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let weight a =
    match a with
        | Name(s) -> Ashes.Text.byteLength(s)
        | Jobs(js) -> Ashes.Collection.List.length(js)
        | Two(s, js) -> Ashes.Collection.List.length(js)
        | Fn(f) -> f(0)

let recursive total xs acc =
    match xs with
        | [] -> acc
        | x :: rest -> total(rest)(acc + weight(x))

let mk v =
    []
    |> churn(3)
    |> Two("s")

let build k =
    (let names = churn(k)([])
    in
        let z = Two("k")(names)
        in
            if k > 3
            then z
            else
                let y = z
                in y)

let recursive cells2 n acc =
    if n == 0
    then acc
    else
        cells2(n - 1)(Name(Ashes.Text.fromInt(n)) :: acc)

let same xs = xs

let front xs =
    match xs with
        | _ :: rest -> rest
        | [] -> []

let recursive named (n: Int) =
    if n == 0
    then []
    else
        let s = "m" + Ashes.Text.fromInt(n)
        in
            (given (x: Int) -> s + Ashes.Text.fromInt(x)) :: named(n - 1)

let recursive count (fs: List(Int -> Str)) (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest ->
            count(rest)(acc + Ashes.Text.byteLength(f(1)))

let recursive two n =
    if n == 0
    then []
    else
        Name(Ashes.Text.fromInt(n)) :: Name("jj") :: two(n - 1)

let recursive three n =
    if n == 0
    then []
    else
        Name(Ashes.Text.fromInt(n)) :: Name("jj") :: Name("kkk") :: three(n - 1)

let recursive between n =
    if n == 0
    then []
    else
        Jobs([]) :: Name("jj") :: Name(Ashes.Text.fromInt(n)) :: between(n - 1)

let recursive chosen n =
    if n == 0
    then []
    else
        (if n % 2 == 0
        then
            n
            |> Ashes.Text.fromInt
            |> Name
        else
            []
            |> churn(2)
            |> Jobs) :: Fn(given (x) -> x + n) :: Name("jj") :: chosen(n - 1)

let recursive bound n =
    if n == 0
    then []
    else
        let more = Name("jj") :: bound(n - 1)
        in
            Name(Ashes.Text.fromInt(n)) :: more

let onto n =
    Name(Ashes.Text.fromInt(n)) :: Name("jj") :: cells2(n)([])

let recursive walked xs =
    match xs with
        | [] -> [Name("end")]
        | x :: rest ->
            if weight(x) > 1
            then x :: Name("w") :: walked(rest)
            else walked(rest)

let a = two(5)

let b = three(4)

let c = between(4)

let d = chosen(5)

let e = bound(6)

let f = onto(3)

let g = walked(a)

let h = named(3)

let noise = cells2(2000)([])

let sums =
    Ashes.Text.fromInt(total(a)(0)) + " " + Ashes.Text.fromInt(total(b)(0)) + " " + Ashes.Text.fromInt(total(c)(0)) + " " + Ashes.Text.fromInt(total(d)(0)) + " " + Ashes.Text.fromInt(total(e)(0)) + " " + Ashes.Text.fromInt(total(f)(0)) + " " + Ashes.Text.fromInt(total(g)(0)) + " " + Ashes.Text.fromInt(count(h)(0))

Ashes.IO.print(usedThunk(Unit) + " " + sums + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + Ashes.Text.fromInt(total(a)(0) + total(g)(0) + count(h)(0)))
