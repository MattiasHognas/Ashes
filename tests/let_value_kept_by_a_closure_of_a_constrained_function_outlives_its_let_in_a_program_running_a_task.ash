// A program that also runs an unrelated task: a closure built outside any task body keeps its capture as a program without tasks does, and everything is released.
// expect: 5873
type Tree =
    | Leaf
    | Node(Tree, Str, Tree)

let recursive churn (n: Int) acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive join (acc: Str) xs =
    match xs with
        | [] -> acc
        | h :: r -> join(acc + h + ",")(r)

let recursive build (n: Int) =
    if n <= 0
    then Leaf
    else
        Node(build(n - 1))("k" + Ashes.Text.fromInt(n))(Leaf)

let recursive show tree =
    match tree with
        | Leaf -> "."
        | Node(l, k, r) -> show(l) + k + show(r)

// The sum leaves the result's type to the caller, which passes how to add it.
let twiceOf f x =
    given (_u) -> f(x) + f(x)

let sumOf f x g y =
    given (_u) -> f(x) + g(y)

let run f = f(Unit)

let single (n: Int) =
    (let xs = churn(n % 3 + 1)([])
    in
        (n, twiceOf(join(""))(xs)))

let mixed (n: Int) =
    (let xs = churn(n % 3 + 1)([])
    in
        let tree = build(n % 2 + 1)
        in
            (n, sumOf(join("a"))(xs)(show)(tree)))

let usedAfter (n: Int) =
    (let xs = churn(n % 3 + 1)([])
    in
        let f =
            twiceOf(join("u"))(xs)
        in
            (xs
            |> join("")
            |> Ashes.Text.byteLength, f))

let onTop (big: List(Str)) (n: Int) =
    (let ys = Ashes.Text.fromInt(n) :: big
    in
        (n, twiceOf(given (zs: List(Str)) ->
            match zs with
                | h :: _ -> h
                | [] -> "none")(ys)))

let ofStr (n: Int) =
    (let s = "s" + Ashes.Text.fromInt(n)
    in
        (n, twiceOf(given (t: Str) -> t + "!")(s)))

let itself (n: Int) =
    (let xs = churn(n % 3 + 1)([])
    in
        twiceOf(join("i"))(xs))

let onward (n: Int) =
    match mixed(n) with
        | (m, f) -> (m + 1, f)

let readPair p =
    match p with
        | (n, f) ->
            n + Ashes.Text.byteLength(run(f))

let recursive keep maker (n: Int) acc =
    if n == 0
    then acc
    else keep(maker)(n - 1)(maker(n) :: acc)

let recursive keepAll (big: List(Str)) (n: Int) acc =
    if n == 0
    then acc
    else keepAll(big)(n - 1)(single(n) :: mixed(n) :: onward(n) :: onTop(big)(n) :: ofStr(n) :: acc)

let recursive total ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest -> total(rest)(acc + readPair(p))

let round (big: List(Str)) (n: Int) =
    readPair(single(n)) + readPair(mixed(n)) + readPair(usedAfter(n)) + readPair(onward(n)) + readPair(onTop(big)(n)) + readPair(ofStr(n)) + Ashes.Text.byteLength(n
    |> itself
    |> run) + total(keep(single)(3)([]))(0)

let recursive go (big: List(Str)) (n: Int) (acc: Int) =
    if n == 0
    then acc
    else go(big)(n - 1)(acc + round(big)(n))

let big = churn(100)([])

let first = mixed(5)

let taskAnswer =
    match 7
    |> async
    |> Ashes.Task.run with
        | Ok(v) -> v
        | Error(_) -> 0

taskAnswer + readPair(first) + go(big)(30)(0) + total(keepAll(big)(10)([]))(0) + readPair(first)
|> Ashes.Text.fromInt
|> Ashes.IO.print
