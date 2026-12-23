// expect: used! 37,10,37,far37,37,37,3, 37,10, 6 191 290 37,10,37,far37,37,37,3, 2000
let num (n: Int) = Ashes.Text.fromInt(n)

let recursive pickFn (fs: List(Int -> Str)) (n: Int) =
    match fs with
        | [] ->
            given (k: Int) -> num(k)
        | f :: tail ->
            if n == 0
            then f
            else pickFn(tail)(n - 1)

let fns n =
    [given (k: Int) -> num(k) + num(n), given (k: Int) -> num(n + k)]

let recursive lengths fs acc =
    match fs with
        | [] -> acc
        | f :: tail ->
            lengths(tail)(acc + Ashes.Text.byteLength(f(1)))

let recursive keep mk n acc =
    if n == 0
    then acc
    else keep(mk)(n - 1)(mk(n) :: acc)

let recursive pickOr other (fs: List(Int -> Str)) (n: Int) =
    match fs with
        | [] -> other
        | f :: tail ->
            if n == 0
            then f
            else
                if n == 100
                then
                    given (k: Int) -> "far" + f(k)
                else pickOr(other)(tail)(n - 1)

let recursive go n acc =
    if n == 0
    then acc
    else
        go(n - 1)(pickFn(fns(n))(1) :: pickFn(fns(n))(2) :: acc)

let app f x = f(x)

let make n =
    pickFn(fns(n))(1)

let shared = fns(7)

let first = pickFn(shared)(0)

let again = pickFn(shared)(0)

let missing = pickFn(shared)(9)

let other = pickOr(first)(shared)

let chosen = [other(0), other(1), other(5), other(100), first, again, missing]

let direct = app(make)(5)

let kept = keep(make)(99)([])

let named = go(99)([])

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + num(n) :: acc)

let noise =
    []
    |> churn(2000)
    |> Ashes.Collection.List.length

let recursive texts fs =
    match fs with
        | [] -> ""
        | f :: tail -> f(3) + "," + texts(tail)

let line =
    texts(chosen) + " " + texts(shared) + " " + direct(1) + " " + num(lengths(kept)(0)) + " " + num(lengths(named)(0)) + " " + texts(chosen) + " " + num(noise)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

Ashes.IO.print(usedThunk(0) + " " + line)
