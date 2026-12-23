// expect: used! 1042
// The declining helper is used: called once, its result printed before the rest.
type Job =
    | name: Str
    | run: Int -> Str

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

let delayList (xs: List(Str)) =
    given (_u: Int) -> join("")(xs)

let beside x (v: Int) =
    (let names = churn(v % 3 + 3)([])
    in (x, Job(name = "j" + Ashes.Text.fromInt(v), run = delayList(names))))

let besideList x (v: Int) =
    (let names = churn(v % 3 + 3)([])
    in (x, [Job(name = "l" + Ashes.Text.fromInt(v), run = delayList(names))]))

let same (v: Int) =
    (let names = churn(v % 3 + 3)([])
    in beside(names)(v))

let readOne p =
    match p with
        | (x, j) -> x + j.name + j.run(0)

let readTwo p =
    match p with
        | (xs, j) -> join("n")(xs) + j.name + j.run(0)

let readMany p =
    match p with
        | (x, j :: _) -> x + j.name + j.run(0)
        | (x, []) -> x

let recursive keep (n: Int) acc =
    if n == 0
    then acc
    else keep(n - 1)(beside("k" + Ashes.Text.fromInt(n))(n) :: acc)

let recursive total ps (acc: Int) =
    match ps with
        | [] -> acc
        | p :: rest ->
            total(rest)(acc + Ashes.Text.byteLength(readOne(p)))

let recursive go (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        go(n - 1)(acc + Ashes.Text.byteLength(readOne(beside("b" + Ashes.Text.fromInt(n))(n)) + readMany(besideList("c")(n)) + readTwo(same(n))))

Ashes.IO.print(usedThunk(Unit) + " " + Ashes.Text.fromInt(go(20)(0) + total(keep(12)([]))(0)))
