// expect: used! 1beta7,gamma7 5x3y3 6c39,c40 40 784 792 784 1000
let num (n: Int) = Ashes.Text.fromInt(n)

let size xs = Ashes.Collection.List.length(xs)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + num(n) :: acc)

let join xs = Ashes.Text.join(",")(xs)

let recursive bare (xs: List(Str)) (n: Int) =
    match xs with
        | [] ->
            given (k: Int) -> num(k)
        | _ :: tail ->
            if n == 0
            then
                given (k: Int) -> num(k) + join(tail)
            else bare(tail)(n - 1)

let recursive optional (xs: List(Str)) (n: Int) =
    match xs with
        | [] -> None
        | x :: tail ->
            if n == 0
            then
                Some(given (k: Int) -> num(k) + x + join(tail))
            else optional(tail)(n - 1)

let recursive paired (xs: List(Str)) (n: Int) =
    match xs with
        | [] ->
            (given (k: Int) -> num(k), 0)
        | _ :: tail ->
            if n == 0
            then
                (given (k: Int) -> num(k) + join(tail), size(tail))
            else paired(tail)(n - 1)

let recursive listed (xs: List(Str)) (n: Int) =
    match xs with
        | [] -> []
        | x :: tail ->
            if n == 0
            then
                [given (k: Int) -> num(k) + x, given (k: Int) -> num(k) + join(tail)]
            else listed(tail)(n - 1)

let recursive keepBare n acc =
    if n == 0
    then acc
    else keepBare(n - 1)(bare(["a" + num(n), "b" + num(n), "d" + num(n)])(0) :: acc)

let recursive keepPaired n acc =
    if n == 0
    then acc
    else
        keepPaired(n - 1)(paired(churn(3)([num(n)]))(1) :: acc)

let recursive keepListed n acc =
    if n == 0
    then acc
    else keepListed(n - 1)(listed(["a" + num(n), "b" + num(n)])(0) :: acc)

let recursive lengths fs acc =
    match fs with
        | [] -> acc
        | f :: tail ->
            lengths(tail)(acc + Ashes.Text.byteLength(f(1)))

let recursive pairLengths ps acc =
    match ps with
        | [] -> acc
        | (f, n) :: tail ->
            pairLengths(tail)(acc + n + Ashes.Text.byteLength(f(1)))

let recursive listLengths ls acc =
    match ls with
        | [] -> acc
        | fs :: tail ->
            acc
            |> lengths(fs)
            |> listLengths(tail)

let fromLiteral n = bare(["alpha" + num(n), "beta" + num(n), "gamma" + num(n)])(0)

let optionalText n =
    match optional(["x" + num(n), "y" + num(n)])(0) with
        | None -> "none"
        | Some(f) -> f(5)

let counted = churn(40)([])

let shared = bare(counted)(37)

let keptBare = keepBare(100)([])

let keptPaired = keepPaired(100)([])

let keptListed = keepListed(100)([])

let single = fromLiteral(7)

let noise =
    []
    |> churn(1000)
    |> size

let line =
    single(1) + " " + optionalText(3) + " " + shared(6) + " " + num(size(counted)) + " " + num(lengths(keptBare)(0)) + " " + num(pairLengths(keptPaired)(0)) + " " + num(listLengths(keptListed)(0)) + " " + num(noise)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

Ashes.IO.print(usedThunk(0) + " " + line)
