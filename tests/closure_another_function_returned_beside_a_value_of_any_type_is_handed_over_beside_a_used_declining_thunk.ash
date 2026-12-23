// expect: used! t91,2,3,4, 1750 t81,2,3,4,5, t91,2,3,4,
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
    given (_u: Int) -> join("")(xs)

// A value of any type beside a closure another function returned over a list this one owns.
let beside x (v: Int) =
    (let names = churn(v % 3 + 3)([])
    in (x, delayList(names)))

let held (v: Int) =
    (let others = churn(v % 2 + 1)([])
    in delayList(others))

let recursive keep (n: Int) acc =
    if n == 0
    then acc
    else
        keep(n - 1)(beside(tag(n))(n) :: beside("lit")(n) :: acc)

let recursive keepLists (n: Int) acc =
    if n == 0
    then acc
    else
        keepLists(n - 1)(beside(churn(n % 2 + 1)([]))(n) :: acc)

let recursive go (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        go(n - 1)(acc + Ashes.Text.byteLength(readStr(beside(tag(n))(n)) + readFun(beside(held(n))(n)) + readList(beside(churn(n % 2 + 1)([]))(n))))

let first =
    beside(tag(9))(4)

Ashes.IO.print(usedThunk(Unit) + " " + readStr(first) + " " + Ashes.Text.fromInt(go(40)(0) + total(readStr)(keep(12)([]))(0) + total(readList)(keepLists(12)([]))(0)) + " " + readStr(beside(tag(8))(5)) + " " + readStr(first))
