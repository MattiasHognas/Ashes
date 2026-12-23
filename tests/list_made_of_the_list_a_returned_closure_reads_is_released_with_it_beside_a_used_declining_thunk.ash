// expect: used! l1,2,3,4,1,2,3,4, 3120 l1,2,3,4,1,2,3,4,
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

// The first part is the list the closure reads, or one made of it: only the caller of `x` knows.
let passed x (v: Int) =
    (let names = churn(v % 3 + 3)([])
    in
        let f = delayList(names)
        in (x(names), f))

let id x = x

let headOf xs =
    match xs with
        | h :: _ -> h
        | [] -> "none"

let onward (v: Int) = passed(id)(v)

let recursive keep (n: Int) acc =
    if n == 0
    then acc
    else keep(n - 1)(passed(id)(n) :: passed(Ashes.Collection.List.reverse)(n) :: onward(n) :: acc)

let recursive keepHeads (n: Int) acc =
    if n == 0
    then acc
    else keepHeads(n - 1)(passed(headOf)(n) :: acc)

let recursive go (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        go(n - 1)(acc + Ashes.Text.byteLength(readList(passed(id)(n)) + readList(passed(Ashes.Collection.List.reverse)(n)) + readStr(passed(headOf)(n)) + readList(onward(n))))

let first = passed(id)(4)

Ashes.IO.print(usedThunk(Unit) + " " + readList(first) + " " + Ashes.Text.fromInt(go(40)(0) + total(readList)(keep(12)([]))(0) + total(readStr)(keepHeads(12)([]))(0)) + " " + readList(first))
