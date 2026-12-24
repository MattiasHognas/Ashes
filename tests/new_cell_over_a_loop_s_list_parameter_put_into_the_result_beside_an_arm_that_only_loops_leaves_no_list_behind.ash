// expect: 30 30 30 30 30 e.k9.x9.30 e.k9.x9.,30 30 30 | 30 30 30 30 30 e.z.k1.x1.30 e.z.k1.x1.,30 30 30 | w.k9.x9.,30 v.3.k9.x9.,30 3.k9.x9.,30 w.k9.x9.3,30 w.k9.x9.,30 e.z.k1.x1.30 e.z.k1.x1.,w.k9.x9.,30 a.k9.x9.,b.k3.x3.,30 w.k9.x9.,30 | w.z.k7.x7.,w.z.k4.x4.,30 v.6.z.k7.x7.,v.3.z.k4.x4.,30 6.z.k9.x9.,3.z.z.z.k9.x9.,30 w.z.k7.x7.6,w.z.k4.x4.3,30 w.z.k7.x7.,w.z.k4.x4.,30 e.z.k1.x1.30 e.z.k1.x1.,w.z.k4.x4.,w.z.k7.x7.,30 a.z.k3.x3.,b.k7.x7.,a.z.k5.x5.,b.k4.x4.,30 w.z.k7.x7.,w.z.k4.x4.,30 | 1326 k9.x9.
// A loop puts a new cell over its list parameter into the list it answers, and its last arm only
// calls itself, so the parameter is placed after both arms are lowered. The cell is an element of
// the list, two cells deep, inside a constructor, bound by a let and handed on as well, consed onto
// an accumulator, or read by a closure; in one loop the parameter is handed on unchanged and in one
// two parameters change places. 0 to 30 rounds, with allocations before each result is shown, and a
// list the caller still holds.
let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else churn(n - 1)("junk" + Ashes.Text.fromInt(n) :: acc)

let text (n: Int) = Ashes.Text.fromInt(n)

let make (n: Int) = ["k" + text(n), "x" + text(n)]

let recursive join (xs: List(Str)) (acc: Str) =
    match xs with
        | [] -> acc
        | x :: rest -> join(rest)(acc + x + ".")

let recursive joinAll (xs: List(List(Str))) (acc: Str) =
    match xs with
        | [] -> acc
        | x :: rest -> joinAll(rest)(acc + join(x)("") + ",")

type Box =
    | Box(List(Str), Int)

let recursive grown (n: Int) (known: List(Str)) =
    if n == 0
    then []
    else
        let made = make(n)
        in
            if n % 3 == 0
            then ("w" :: known) :: grown(n - 1)(made)
            else grown(n - 1)("z" :: made)

let recursive deeper (n: Int) (known: List(Str)) =
    if n == 0
    then []
    else
        let made = make(n)
        in
            if n % 3 == 0
            then ("v" :: text(n) :: known) :: deeper(n - 1)(made)
            else deeper(n - 1)("z" :: made)

let recursive kept (n: Int) (known: List(Str)) =
    if n == 0
    then []
    else
        if n % 3 == 0
        then (text(n) :: known) :: kept(n - 1)(known)
        else kept(n - 1)("z" :: known)

let recursive boxes (n: Int) (known: List(Str)) =
    if n == 0
    then []
    else
        let made = make(n)
        in
            if n % 3 == 0
            then Box("w" :: known)(n) :: boxes(n - 1)(made)
            else boxes(n - 1)("z" :: made)

let recursive named (n: Int) (known: List(Str)) =
    if n == 0
    then []
    else
        let made = make(n)
        in
            if n % 3 == 0
            then
                let c = "w" :: known
                in c :: named(n - 1)(c)
            else named(n - 1)("z" :: made)

let recursive ended (n: Int) (known: List(Str)) =
    if n == 0
    then "e" :: known
    else
        let made = make(n)
        in
            if n % 3 == 0
            then ended(n - 1)("w" :: known)
            else ended(n - 1)("z" :: made)

let recursive built (n: Int) (known: List(Str)) (acc: List(List(Str))) =
    if n == 0
    then ("e" :: known) :: acc
    else
        let made = make(n)
        in
            if n % 3 == 0
            then built(n - 1)(made)(("w" :: known) :: acc)
            else built(n - 1)("z" :: made)(acc)

let recursive crossed (n: Int) (a: List(Str)) (b: List(Str)) =
    if n == 0
    then []
    else
        if n % 3 == 0
        then ("a" :: a) :: ("b" :: b) :: crossed(n - 1)(b)(a)
        else
            n
            |> make
            |> crossed(n - 1)("z" :: b)

let recursive closures (n: Int) (known: List(Str)) =
    if n == 0
    then []
    else
        let made = make(n)
        in
            if n % 3 == 0
            then
                (let c = "w" :: known
                in
                    given (u: Unit) -> join(c)("")) :: closures(n - 1)(made)
            else closures(n - 1)("z" :: made)

let recursive run (fs: List(Unit -> Str)) (acc: Str) =
    match fs with
        | [] -> acc
        | f :: rest -> run(rest)(acc + f(Unit) + ",")

let recursive showBoxes (ps: List(Box)) (acc: Str) =
    match ps with
        | [] -> acc
        | Box(a, k) :: rest -> showBoxes(rest)(acc + join(a)("") + text(k) + ",")

let shared = make(9)

let after (s: Str) =
    s + text([]
    |> churn(30)
    |> Ashes.Collection.List.length)

let one (n: Int) =
    Ashes.Text.join(" ")([""
    |> joinAll(grown(n)(shared))
    |> after, ""
    |> joinAll(deeper(n)(shared))
    |> after, ""
    |> joinAll(kept(n)(shared))
    |> after, ""
    |> showBoxes(boxes(n)(shared))
    |> after, ""
    |> joinAll(named(n)(shared))
    |> after, ""
    |> join(ended(n)(shared))
    |> after, ""
    |> joinAll(built(n)(shared)([]))
    |> after, ""
    |> joinAll(3
    |> make
    |> crossed(n)(shared))
    |> after, ""
    |> run(closures(n)(shared))
    |> after])

Ashes.IO.print(one(0) + " | " + one(1) + " | " + one(3) + " | " + one(7) + " | " + text(30
|> one
|> Ashes.Text.byteLength) + " " + join(shared)(""))
