// expect: used! 1670
// The declining helper is used: called once, its result printed before the rest.
type Held(F) =
    | Held(F, Int)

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

// The closure never reads its argument, so its type is open.
let delayList (xs: List(Str)) =
    given (_u) -> join("")(xs)

let pair (n: Int) =
    (tag(n), []
    |> churn(n % 3 + 2)
    |> delayList)

let named (n: Int) =
    (let f =
        []
        |> churn(n % 3 + 2)
        |> delayList
    in (tag(n), f))

let inType (n: Int) =
    Held([]
    |> churn(n % 3 + 2)
    |> delayList)(n)

let inList (n: Int) =
    [[]
    |> churn(n % 3 + 1)
    |> delayList, []
    |> churn(2)
    |> delayList]

let readHeld h =
    match h with
        | Held(f, n) -> f(0) + tag(n)

let recursive readAll fs (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> readAll(rest)(acc + f(0))

let recursive keep (n: Int) acc =
    if n == 0
    then acc
    else keep(n - 1)(pair(n) :: named(n) :: acc)

let recursive keepHeld (n: Int) acc =
    if n == 0
    then acc
    else keepHeld(n - 1)(inType(n) :: acc)

let recursive go (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        go(n - 1)(acc + Ashes.Text.byteLength(readStr(pair(n)) + readStr(named(n)) + readHeld(inType(n)) + readAll(inList(n))("")))

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(go(40)(0) + total(readStr)(keep(12)([]))(0) + total(readHeld)(keepHeld(12)([]))(0)))
