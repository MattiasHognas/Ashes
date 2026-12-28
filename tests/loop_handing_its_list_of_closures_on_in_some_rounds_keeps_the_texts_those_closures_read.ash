// expect: t1,t2,t4,t5,t7,| t1,t2,t4,t5,t7,t8,t10,t11,| t2,t4,t6,| t1,t2,t4,t5,t7,0 | t1.t2.t4.t5.0 | n1,n2,n4,n5,n7,| x,t1,x,t2,x,t4,| t2,t3,t4,/t1,t5,used!
// A loop puts a closure over a new text in front of its state in some rounds, through a call whose
// answer a let binds, and hands the state on as it is in the others: the closures of the state
// still read the texts of the rounds before. A list, an optional closure and a variant of closures,
// every third round and every second, one more cell in front of the answer, two states that change
// places, and functions of another function. A stored thunk keeps the closures' type in the arena.
type Chain =
    | End(Str)
    | Link(Str -> Str, Chain)

let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let tx (i: Int) = "t" + Ashes.Text.fromInt(i)

let recursive all (xs: List(Str -> Str)) =
    match xs with
        | [] -> ""
        | g :: rest -> g("") + "," + all(rest)

let add (t: Str) (s: List(Str -> Str)) =
    (given (u: Str) -> u + t) :: s

let recursive third (i: Int) (s: List(Str -> Str)) =
    if i <= 0
    then s
    else
        let made =
            add(tx(i))(s)
        in
            if i % 3 == 0
            then third(i - 1)(s)
            else third(i - 1)(made)

let recursive second (i: Int) (s: List(Str -> Str)) =
    if i <= 0
    then s
    else
        let made =
            add(tx(i))(s)
        in
            if i % 2 == 0
            then second(i - 1)(made)
            else second(i - 1)(s)

let recursive fronted (i: Int) (s: List(Str -> Str)) =
    if i <= 0
    then s
    else
        let made =
            add(tx(i))(s)
        in
            if i % 3 == 0
            then fronted(i - 1)(s)
            else
                fronted(i - 1)((given (u: Str) -> u + "x") :: made)

let recursive changing (i: Int) (a: List(Str -> Str)) (b: List(Str -> Str)) =
    if i <= 0
    then all(a) + "/" + all(b)
    else
        let made =
            add(tx(i))(b)
        in
            if i % 3 == 0
            then changing(i - 1)(made)(a)
            else
                a
                |> add(tx(i))
                |> changing(i - 1)(b)

let over (t: Str) (m: Maybe(Str -> Str)) =
    match m with
        | Some(g) ->
            Some(given (u: Str) -> t + "," + g(u))
        | None -> None

let recursive optional (i: Int) (s: Maybe(Str -> Str)) =
    if i <= 0
    then s
    else
        let made =
            over(tx(i))(s)
        in
            if i % 3 == 0
            then optional(i - 1)(s)
            else optional(i - 1)(made)

let link (t: Str) (s: Chain) =
    Link(given (u: Str) -> u + t)(s)

let recursive linked (i: Int) (s: Chain) =
    if i <= 0
    then s
    else
        let made =
            link(tx(i))(s)
        in
            if i % 3 == 0
            then linked(i - 1)(s)
            else linked(i - 1)(made)

let recursive chained (c: Chain) =
    match c with
        | End(t) -> t
        | Link(g, rest) -> g("") + "." + chained(rest)

let nested (z: Int) =
    (let label (i: Int) = "n" + Ashes.Text.fromInt(i * z)
    in
        let put (t: Str) (s: List(Str -> Str)) =
            (given (u: Str) -> u + t) :: s
        in
            let recursive inner (i: Int) (s: List(Str -> Str)) =
                if i <= 0
                then s
                else
                    let made =
                        put(label(i))(s)
                    in
                        if i % 3 == 0
                        then inner(i - 1)(s)
                        else inner(i - 1)(made)
            in
                []
                |> inner(7)
                |> all)

let answered =
    match optional(7)(Some(given (u: Str) -> u + "0")) with
        | Some(g) -> g("")
        | None -> "none"

let used =
    match storedThunks with
        | t :: _ -> t(0)
        | [] -> ""

Ashes.IO.print(all(third(7)([])) + "| " + all(third(11)([])) + "| " + all(second(7)([])) + "| " + answered + " | " + chained(linked(5)(End("0"))) + " | " + nested(1) + "| " + all(fronted(4)([])) + "| " + changing(5)([])([]) + used)
