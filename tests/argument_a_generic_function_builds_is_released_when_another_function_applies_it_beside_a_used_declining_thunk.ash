// expect: used! 0 1092 165600 c2,c3,i7 c1 c1c1 1104 c2,c3,i9 1000
let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let num (n: Int) = Ashes.Text.fromInt(n)

let junk = churn(100)([])

let size xs = Ashes.Collection.List.length(xs)

let recursive stage (xs: List(Str)) (extra: Int) =
    match xs with
        | [] -> extra + size(junk) * 10
        | _ :: tail -> stage(tail)(extra + 1)

let recursive three (xs: List(Str)) (a: Int) (b: Int) =
    match xs with
        | [] -> a + b + size(junk) * 10
        | _ :: tail -> three(tail)(a + 1)(b)

let recursive last (xs: List(Str)) (n: Int) =
    match xs with
        | [] -> ("none", n)
        | x :: [] -> (x, n + size(junk) * 10 + 100)
        | _ :: tail -> last(tail)(n)

let recursive rest (xs: List(Str)) (n: Int) =
    match xs with
        | [] -> []
        | _ :: tail ->
            if size(junk) == n
            then tail
            else rest(tail)(n)

let recursive maybe (xs: List(Str)) (n: Int) =
    match xs with
        | [] -> None
        | x :: tail ->
            if size(junk) == n
            then Some(x)
            else maybe(tail)(n)

let text m =
    match m with
        | None -> "none"
        | Some(s) -> s

let inner g n =
    g(churn(3)(["i" + num(n)]))(100)

let outer f g n = f(g)(n)

let twice f g n = (f(g)(n), f(g)(n + 1))

let applyTo x f = f(x)

let far f g n =
    outer(outer(f))(g)(n)

let recursive keepLists n acc =
    if n == 0
    then acc
    else keepLists(n - 1)(outer(inner)(rest)(n) :: acc)

let recursive keepNumbers n acc =
    if n == 0
    then acc
    else keepNumbers(n - 1)(outer(inner)(stage)(n) :: acc)

let recursive bytes lists acc =
    match lists with
        | [] -> acc
        | xs :: tail ->
            bytes(tail)(acc + Ashes.Text.byteLength(Ashes.Text.join("")(xs)))

let recursive sum ns acc =
    match ns with
        | [] -> acc
        | n :: tail -> sum(tail)(acc + n)

let none = keepLists(0)([])

let lists = keepLists(150)([])

let numbers = keepNumbers(150)([])

let one = outer(inner)(rest)(7)

let first = outer(inner)(maybe)(7)

let pair = twice(inner)(maybe)(3)

let applied = applyTo(stage)(inner)(3)

let distant = far(inner)(rest)(9)

let noise =
    []
    |> churn(1000)
    |> size

let pairText =
    match pair with
        | (a, b) -> text(a) + text(b)

let line =
    num(size(none)) + " " + num(bytes(lists)(0)) + " " + num(sum(numbers)(0)) + " " + Ashes.Text.join(",")(one) + " " + text(first) + " " + pairText + " " + num(applied) + " " + Ashes.Text.join(",")(distant) + " " + num(noise)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

Ashes.IO.print(usedThunk(0) + " " + line)
