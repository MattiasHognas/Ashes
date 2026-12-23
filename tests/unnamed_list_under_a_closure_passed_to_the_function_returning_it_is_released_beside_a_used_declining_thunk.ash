// expect: used! 2450
// The declining helper is used: called once, its result printed before the rest.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let recursive churn (n: Int) acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let recursive join (acc: Str) xs =
    match xs with
        | [] -> acc
        | h :: r -> join(acc + h + ",")(r)

let recursive total read kept (acc: Int) =
    match kept with
        | [] -> acc
        | p :: rest ->
            total(read)(rest)(acc + Ashes.Text.byteLength(read(p)))

let readStr p =
    match p with
        | (x, f) -> x + f(0)

let readFun p =
    match p with
        | (g, f) -> g(1) + f(0)

let readList p =
    match p with
        | (xs, f) -> join("l")(xs) + f(0)

let tag (n: Int) = "t" + Ashes.Text.fromInt(n)

let delayList (xs: List(Str)) =
    given (_u) -> join("")(xs)

let beside x (v: Int) =
    (let names = churn(v % 3 + 3)([])
    in (x, delayList(names)))

let single x = (x, tag(1))

let readFirst p =
    match p with
        | (f, s) -> f(0) + s

// The list under each closure passed on has no name.
let made (n: Int) =
    beside([]
    |> churn(n % 3 + 1)
    |> delayList)(n)

let wrapped (n: Int) =
    []
    |> churn(n % 3 + 1)
    |> delayList
    |> single

let listed (n: Int) =
    [[]
    |> churn(n % 2 + 1)
    |> delayList]

let nested (n: Int) =
    (beside([]
    |> churn(2)
    |> delayList)(n), n)

let recursive readAll fs (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> readAll(rest)(acc + f(0))

let readNested p =
    match p with
        | (q, n) -> readFun(q) + tag(n)

let recursive keep (n: Int) acc =
    if n == 0
    then acc
    else
        keep(n - 1)(made(n) :: beside([]
        |> churn(2)
        |> delayList)(n) :: acc)

let recursive keepNested (n: Int) acc =
    if n == 0
    then acc
    else keepNested(n - 1)(nested(n) :: acc)

let recursive go (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        go(n - 1)(acc + Ashes.Text.byteLength(readFun(made(n)) + readFirst(wrapped(n)) + readAll(listed(n))("") + readNested(nested(n)) + readFun(beside([]
        |> churn(3)
        |> delayList)(n))))

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(go(40)(0) + total(readFun)(keep(12)([]))(0) + total(readNested)(keepNested(12)([]))(0)))
