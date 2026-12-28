// expect: 1t:;|q;2,2j;|3t:;2,2j;1t:;|2,2j;0;|0;0;|1t:;2,2j;1t:;;13164;3t:;2,2j;1t:;;1000
// A function applying one it was given returns a list of a recursive variant: with one element, two,
// a whole recursion's, the list it was handed with a new head, that list as it is, and one built by a
// second such function. Called once, 400 times in a loop, and read again after 1,000 further
// allocations; the list handed in is read again too.
type Job =
    | Name(Str)
    | Jobs(List(Str))
    | Two(Str, List(Job))

let num (n: Int) = Ashes.Text.fromInt(n)

let mk (v: Int) =
    (let s = num(v)
    in
        if v % 2 == 0
        then Jobs([s, s + "j"])
        else Two(s + "t")([Name(s)]))

let show (a: Job) =
    match a with
        | Name(s) -> s
        | Jobs(js) -> Ashes.Text.join(",")(js)
        | Two(s, _) -> s + ":"

let recursive all (xs: List(Job)) (s: Str) =
    match xs with
        | [] -> s
        | x :: rest -> all(rest)(s + show(x) + ";")

let through f (n: Int) (acc: List(Job)) = f(n)(acc)

let twice f (n: Int) (acc: List(Job)) =
    acc
    |> through(f)(n + 1)
    |> through(f)(n)

let one (n: Int) (acc: List(Job)) =
    (let x = mk(n)
    in x :: acc)

let two (n: Int) (acc: List(Job)) =
    (let x = mk(n)
    in Name("q") :: x :: acc)

let recursive down (n: Int) (acc: List(Job)) =
    if n == 0
    then acc
    else mk(n) :: down(n - 1)(acc)

let handed (n: Int) (acc: List(Job)) = acc

let given0 =
    [0
    |> num
    |> Name]

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("filler" + num(n) :: acc)

let recursive repeat (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        repeat(n - 1)(acc + Ashes.Text.byteLength(all(through(one)(n % 9)(given0))("") + all(through(two)(n % 9)([]))("") + all(through(down)(n % 5)([]))("") + all(through(handed)(n)(given0))("") + all(twice(one)(n % 8)([]))("")))

let kept = through(down)(3)([])

let shown =
    all(through(one)(1)([]))("") + "|" + all(through(two)(2)([]))("") + "|" + all(kept)("") + "|" + all(through(one)(2)(given0))("") + "|" + all(through(handed)(2)(given0))("") + all(given0)("") + "|" + all([]
    |> through(one)(1)
    |> twice(one)(1))("")

let total = repeat(400)(0)

let noise = churn(1000)([])

Ashes.IO.print(shown + ";" + num(total) + ";" + all(kept)("") + ";" + num(noise))
