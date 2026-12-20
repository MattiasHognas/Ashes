// expect: 1003 s1002 3 2 | 3 none 3 2 | 1003 1000
type Rose =
    | Leaf(Str)
    | Branch(Maybe(List(Rose)))

type Pair(a, b) =
    | Pair(a, b)

type Counter =
    | next: Int
    | label: Str
    | seen: List(Str)

type Walk =
    | counter: Counter
    | rose: Maybe(Rose)
    | pairs: Pair(Int, Pair(Maybe(Int), Pair(Str, List(Int))))
    | steps: Int

let tick : Counter -> (Str, Counter) =
    given (counter) -> ("s" + Ashes.Text.fromInt(counter.next), (counter with next = counter.next + 1))

let recursive advance (n: Int) (names: List(Str)) (walk: Walk) =
    match n with
        | 0 -> (walk, names)
        | _ ->
            match tick(walk.counter) with
                | (name, nextCounter) -> advance(n - 1)(name :: names)((walk with counter = nextCounter, steps = walk.steps + 1))

let recursive roseSize (rose: Rose) =
    match rose with
        | Leaf(_) -> 1
        | Branch(None) -> 0
        | Branch(Some(children)) -> sizeAll(children)(0)
and sizeAll (children: List(Rose)) (total: Int) =
    match children with
        | [] -> total
        | child :: rest -> sizeAll(rest)(total + roseSize(child))

let recursive length (xs: List(Str)) (n: Int) =
    match xs with
        | [] -> n
        | _ :: rest -> length(rest)(n + 1)

let headOr (xs: List(Str)) =
    match xs with
        | x :: _ -> x
        | [] -> "none"

let pairDepth (walk: Walk) =
    match walk.pairs with
        | Pair(_, Pair(Some(n), Pair(_, _))) -> n
        | _ -> 0

let start =
    Walk(counter = Counter(next = 3, label = "c", seen = ["a"]), rose = Some(Branch(Some([Leaf("x"), Branch(Some([Leaf("y"), Leaf("z")])), Branch(None)]))), pairs = [3]
    |> Pair("p")
    |> Pair(Some(2))
    |> Pair(1), steps = 0)

let churned (n: Int) =
    match advance(n)([])(start) with
        | (_, names) -> length(names)(0)

let describe (n: Int) =
    match advance(n)([])(start) with
        | (walk, names) ->
            match (churned(1000), walk.counter, walk.rose) with
                | (_, counter, Some(rose)) ->
                    Ashes.Text.fromInt(counter.next) + " " + headOr(names) + " " + Ashes.Text.fromInt(roseSize(rose)) + " " + Ashes.Text.fromInt(pairDepth(walk))
                | _ -> "?"

let total =
    match advance(1000)([])(start) with
        | (walk, names) ->
            match walk.counter with
                | counter ->
                    Ashes.Text.fromInt(counter.next) + " " + Ashes.Text.fromInt(length(names)(0))
in Ashes.IO.print(describe(1000) + " | " + describe(0) + " | " + total)
