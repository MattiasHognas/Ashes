// expect: used! 10 14 6 16 22 2 48 2000 80
// A cell with a constant head is put in front of one with a computed head, for a type that may
// hold a function: bound by a let and answered, put behind further cells, handed on by a loop, or
// only read. The constant cell stays in the arena and was the only holder of the computed one,
// which was built on the counted heap, so that cell and what it held stayed behind.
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

let recursive plain n =
    if n == 0
    then []
    else
        let more =
            Name("b") :: Name(Ashes.Text.fromInt(n)) :: plain(n - 1)
        in more

let recursive further n =
    if n == 0
    then []
    else
        let more =
            Name(Ashes.Text.fromInt(n)) :: further(n - 1)
        in
            if n % 3 == 0
            then more
            else Name("t") :: Name("u") :: more

let recursive matched n =
    if n == 0
    then []
    else
        match matched(n - 1) with
            | x :: rest ->
                Name("b") :: Name(Ashes.Text.fromInt(n)) :: x :: rest
            | [] ->
                Name("e") :: Name(Ashes.Text.fromInt(n)) :: []

let recursive bound n =
    if n == 0
    then []
    else
        let more =
            Name("b") :: Name(Ashes.Text.fromInt(n)) :: bound(n - 1)
        in
            if n % 3 == 0
            then Name("t") :: more
            else more

let recursive onto n acc =
    if n == 0
    then
        Name("end") :: Name(Ashes.Text.fromInt(n)) :: acc
    else
        let more =
            Name("b") :: Name(Ashes.Text.fromInt(n)) :: acc
        in onto(n - 1)(more)

let read n =
    (let xs =
        Name("b") :: Name(Ashes.Text.fromInt(n)) :: []
    in
        if total(xs)(0) > 100
        then []
        else xs)

let recursive twice xs =
    match xs with
        | [] -> []
        | x :: rest ->
            let more =
                Name("c") :: Name(x
                |> weight
                |> Ashes.Text.fromInt) :: twice(rest)
            in x :: more

let a = plain(5)

let b = further(6)

let c = matched(3)

let d = bound(7)

let e = onto(4)(a)

let f = read(3)

let g = twice(d)

let noise = cells2(2000)([])

let sums =
    Ashes.Text.fromInt(total(a)(0)) + " " + Ashes.Text.fromInt(total(b)(0)) + " " + Ashes.Text.fromInt(total(c)(0)) + " " + Ashes.Text.fromInt(total(d)(0)) + " " + Ashes.Text.fromInt(total(e)(0)) + " " + Ashes.Text.fromInt(total(f)(0)) + " " + Ashes.Text.fromInt(total(g)(0))

Ashes.IO.print(usedThunk(Unit) + " " + sums + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(noise)) + " " + Ashes.Text.fromInt(total(a)(0) + total(e)(0) + total(g)(0)))
