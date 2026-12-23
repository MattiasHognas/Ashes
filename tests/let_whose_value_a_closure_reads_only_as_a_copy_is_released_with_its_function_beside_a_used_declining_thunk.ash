// expect: used! c1,1,2,3,4, 1,2,3,4, 1,2,3,4,5, 1,2,1,2, 1,2,3,;1,2,3,; 4,3,2,1, 15m.5m1. 1,2,3,4,/1,2,3,4,/1,2,3,1,2,/1,2,3,4,5,/1,2,3,4,5,/1,2,3,4,1,/1,2,3,/1,2,3,/1,2,1,2,/ 3335 2893 c1,1,2,3,4, 1,2,3,4, 1,2,3,4,5, 1,2,1,2, 1,2,3,;1,2,3,; 4,3,2,1, 15m.5m1. 1,2,3,4,/1,2,3,4,/1,2,3,1,2,/1,2,3,4,5,/1,2,3,4,5,/1,2,3,4,1,/1,2,3,/1,2,3,/1,2,1,2,/
// The declining helper is used: called once, its result printed before the rest.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let num (n: Int) = Ashes.Text.fromInt(n)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(num(n) :: acc)

let recursive sumLen xs =
    match xs with
        | [] -> 0
        | h :: r -> Ashes.Text.byteLength(h) + sumLen(r)

let recursive join (acc: Str) xs =
    match xs with
        | [] -> acc
        | h :: r -> join(acc + h + ",")(r)

// The value is passed as a copy: the callee leaves its type open.
let delay f x =
    given (_u) -> f(x)

// The value is passed as it is: the closure reads the caller's list.
let delayList (xs: List(Str)) =
    given (_u) -> join("")(xs)

let delayBoth f x (ys: List(Str)) =
    given (_u) -> f(x) + join("")(ys)

let cell (v: Int) =
    (let names = churn(v % 3 + 3)([])
    in
        (delay(join(""))("c" + num(v) :: names), names))

let bare (v: Int) =
    (let names = churn(v % 3 + 3)([])
    in
        (delay(join(""))(names), v))

let lent (v: Int) =
    (let names = churn(v % 3 + 3)([])
    in (delayList(names), v))

let mixed (v: Int) =
    (let names = churn(v % 3 + 2)([])
    in
        let others = churn(v % 2 + 1)([])
        in
            (delayBoth(join(""))(names)(others), v))

let twice (v: Int) =
    (let names = churn(v % 3 + 2)([])
    in
        [delay(join(""))(names), delayList(names)])

// Lowered for strings, whose list is copied, and for closures, whose list cannot be.
let held f xs =
    (let kept = Ashes.Collection.List.reverse(xs)
    in
        kept
        |> delay(f)
        |> Some)

let recursive runAll (acc: Str) fs =
    match fs with
        | [] -> acc
        | f :: r -> runAll(acc + f(1) + ".")(r)

let makers (n: Int) =
    (let text = num(n) + "m"
    in
        [given (k: Int) -> text + num(k), given (k: Int) -> num(k) + text])

let readPair p =
    match p with
        | (f, _) -> f(0)

let recursive readList (acc: Str) fs =
    match fs with
        | [] -> acc
        | f :: r -> readList(acc + f(0) + ";")(r)

let readSome o =
    match o with
        | Some(f) -> f(0)
        | None -> "none"

let recursive keep (n: Int) acc =
    if n == 0
    then acc
    else keep(n - 1)(bare(n) :: lent(n) :: mixed(n) :: acc)

let recursive readAll (acc: Str) ps =
    match ps with
        | [] -> acc
        | p :: r -> readAll(acc + readPair(p) + "/")(r)

let recursive go (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        go(n - 1)(acc + Ashes.Text.byteLength(readPair(cell(n)) + readPair(bare(n)) + readPair(lent(n)) + readPair(mixed(n)) + readList("")(twice(n)) + readSome([]
        |> churn(3)
        |> held(join(""))) + readSome(n
        |> makers
        |> held(runAll("")))))

let c1 = cell(1)

let b1 = bare(1)

let l1 = lent(2)

let m1 = mixed(3)

let t1 = twice(4)

let h1 =
    []
    |> churn(4)
    |> held(join(""))

let h2 =
    5
    |> makers
    |> held(runAll(""))

let ps = keep(3)([])

let noise =
    []
    |> churn(1000)
    |> sumLen

let show (u: Int) = readPair(c1) + " " + readPair(b1) + " " + readPair(l1) + " " + readPair(m1) + " " + readList("")(t1) + " " + readSome(h1) + " " + readSome(h2) + " " + readAll("")(ps)

Ashes.IO.print(usedThunk(Unit) + " " + show(0) + " " + num(go(50)(0)) + " " + num(noise) + " " + show(1))
