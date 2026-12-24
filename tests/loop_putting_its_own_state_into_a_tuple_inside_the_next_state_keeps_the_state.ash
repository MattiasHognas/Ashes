// expect: t1,t2,t4,t5,t7,0 t1,t2,t4,t1,t2,t4,t5,t7,0 0 | 1:2:4:5:7:0 | t1/t2/t4/t5/t7/0 | t1.t3.0 t2.t4.0 | 0,0,0,0,0,0,0,0 | odd,t2,odd,t4,0 | n1 n2 n4 n5 n7 0 | [t1[t2[t4[t5[t7[0
// A variant holds a tuple with a value of the variant itself, and a loop builds its next state from
// the state it is given: P((t, s)). The tuple is a counted value of its own, released apart from the
// state. Handed on as it is every third round, an optional tuple, a tuple in a tuple, two states
// that change places, the state twice in one tuple, a let around the tuple, functions of another
// function, and a list of tuples.
type Chain =
    | End(Str)
    | Link((Str, Chain))

type Counted =
    | Stop
    | Count((Int, Counted))

type Option =
    | Maybe(Maybe((Str, Option)))

type Deep =
    | Bottom(Str)
    | Deep((Str, (Int, Deep)))

type Twin =
    | Leaf(Str)
    | Twin((Twin, Twin))

type Listed =
    | Listed(List((Str, Listed)))

let tx (i: Int) = "t" + Ashes.Text.fromInt(i)

let recursive chain (c: Chain) =
    match c with
        | End(t) -> t
        | Link((t, rest)) -> t + "," + chain(rest)

let recursive linked (i: Int) (s: Chain) =
    if i <= 0
    then s
    else
        if i % 3 == 0
        then linked(i - 1)(s)
        else linked(i - 1)(Link((tx(i), s)))

let recursive counted (c: Counted) =
    match c with
        | Stop -> "0"
        | Count((n, rest)) -> Ashes.Text.fromInt(n) + ":" + counted(rest)

let recursive counting (i: Int) (s: Counted) =
    if i <= 0
    then s
    else
        if i % 3 == 0
        then counting(i - 1)(s)
        else counting(i - 1)(Count((i, s)))

let recursive optional (o: Option) =
    match o with
        | Maybe(Some((t, rest))) -> t + "/" + optional(rest)
        | Maybe(None) -> "0"

let recursive opting (i: Int) (s: Option) =
    if i <= 0
    then s
    else
        if i % 3 == 0
        then opting(i - 1)(s)
        else opting(i - 1)(Maybe(Some((tx(i), s))))

let recursive swapped (i: Int) (a: Chain) (b: Chain) =
    if i <= 0
    then (a, b)
    else swapped(i - 1)(b)(Link((tx(i), a)))

let recursive dotted (c: Chain) =
    match c with
        | End(t) -> t
        | Link((t, rest)) -> t + "." + dotted(rest)

let recursive leaves (t: Twin) =
    match t with
        | Leaf(name) -> name
        | Twin((left, right)) -> leaves(left) + "," + leaves(right)

let recursive doubled (i: Int) (s: Twin) =
    if i <= 0
    then s
    else doubled(i - 1)(Twin((s, s)))

let recursive named (i: Int) (s: Chain) =
    if i <= 0
    then s
    else
        named(i - 1)(let pair =
            if i % 2 == 0
            then (tx(i), s)
            else ("odd", s)
        in Link(pair))

let nested (z: Int) =
    (let label (i: Int) = "n" + Ashes.Text.fromInt(i * z)
    in
        let recursive shown (d: Deep) =
            match d with
                | Bottom(t) -> t
                | Deep((t, (_, rest))) -> t + " " + shown(rest)
        in
            let recursive deeper (i: Int) (s: Deep) =
                if i <= 0
                then s
                else
                    if i % 3 == 0
                    then deeper(i - 1)(s)
                    else deeper(i - 1)(Deep((label(i), (i, s))))
            in
                Bottom("0")
                |> deeper(7)
                |> shown)

let recursive listed (l: Listed) =
    match l with
        | Listed((t, rest) :: _) -> "[" + t + listed(rest)
        | Listed([]) -> "[0"

let recursive listing (i: Int) (s: Listed) =
    if i <= 0
    then s
    else
        if i % 3 == 0
        then listing(i - 1)(s)
        else listing(i - 1)(Listed([(tx(i), s)]))

let start = End("0")

let once = linked(7)(start)

let swaps =
    match swapped(4)(start)(start) with
        | (a, b) -> dotted(b) + " " + dotted(a)

Ashes.IO.print(chain(once) + " " + chain(linked(4)(once)) + " " + chain(start) + " | " + counted(counting(7)(Stop)) + " | " + optional(opting(7)(Maybe(None))) + " | " + swaps + " | " + leaves(doubled(3)(Leaf("0"))) + " | " + chain(named(4)(start)) + " | " + nested(1) + " | " + listed(listing(7)(Listed([]))))
