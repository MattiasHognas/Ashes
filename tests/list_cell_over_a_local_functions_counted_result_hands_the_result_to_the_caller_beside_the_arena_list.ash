// expect: 51 88 148 2605121 5002750000
// A function conses the result of a local function's call onto its list parameter and returns the
// cell (`let inner y = bump(y)(3) in inner(pick(ts)) :: ts`). The call hands its counted result
// over, and the cell is an arena cell that owns nothing. The same with the result under a `let`, in
// a tuple at the head, twice in one list, over a tail built here, with the list returned through a
// second function, kept in a loop's accumulator, read after 1,000 further allocations, and thrown
// away by its caller.
type T =
    | Leaf(Int)
    | Node(T, Int)

let recursive value t =
    match t with
        | Leaf(v) -> v
        | Node(l, v) -> v + value(l)

let recursive totals ts sum =
    match ts with
        | [] -> sum
        | h :: t -> totals(t)(sum + value(h))

let recursive pairTotals ps sum =
    match ps with
        | [] -> sum
        | (h, k) :: t -> pairTotals(t)(sum + value(h) + k)

let recursive bump acc n =
    if n <= 0
    then acc
    else
        match acc with
            | Leaf(v) ->
                bump(Node(Leaf(v))(n))(n - 1)
            | Node(l, v) ->
                bump(Node(l)(v + 1))(n - 1)

let recursive churn n acc =
    match n with
        | 0 -> acc
        | _ -> churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let noise k =
    []
    |> churn(k)
    |> Ashes.Collection.List.length

let none = Leaf(0)

let pick ts =
    match ts with
        | h :: _ -> h
        | [] -> none

let recursive fresh n acc =
    if n <= 0
    then acc
    else fresh(n - 1)(Node(Leaf(n))(n) :: acc)

let onto x ts =
    (let inner y = bump(y)(3)
    in
        inner(pick(ts)) :: ts)

let underLet x ts =
    (let inner y = bump(y)(x)
    in
        let made =
            ts
            |> pick
            |> inner
        in made :: ts)

let inTuple x ps =
    (let inner y = bump(y)(3)
    in (inner(Leaf(x)), x) :: ps)

let twice x ts =
    (let inner y = bump(y)(3)
    in
        inner(pick(ts)) :: inner(Leaf(x)) :: ts)

let overBuilt x =
    (let inner y = bump(y)(2)
    in inner(Leaf(x)) :: fresh(2)([]))

let through x ts = onto(x)(ts)

let recursive gathered i ts acc =
    if i <= 0
    then acc
    else
        gathered(i - 1)(ts)(totals(twice(i)(ts))(0) :: totals(through(i)(ts))(0) :: acc)

let recursive sumAll xs sum =
    match xs with
        | [] -> sum
        | x :: rest -> sumAll(rest)(sum + x)

let late x =
    (let ts = fresh(3)([])
    in
        let made = underLet(x)(ts)
        in
            if noise(1000) < 0
            then 0
            else totals(made)(0))

let discarded x =
    (let ts = fresh(2)([])
    in
        let unused = twice(x)(ts)
        in noise(x))

let run n =
    (let ts = fresh(n % 4)([])
    in
        totals(onto(n)(ts))(0) + totals(underLet(n % 5)(ts))(0) + pairTotals(inTuple(n)([(Leaf(1), 2)]))(0) + totals(twice(n)(ts))(0) + totals(overBuilt(n))(0) + totals(through(n)(ts))(0) + sumAll(gathered(n % 3)(ts)([]))(0) + late(n) + discarded(n % 4))

let recursive rounds n sum =
    if n <= 0
    then sum
    else rounds(n - 1)(sum + run(n))

Ashes.IO.print(Ashes.Text.fromInt(run(0)) + " " + Ashes.Text.fromInt(run(1)) + " " + Ashes.Text.fromInt(run(2)) + " " + Ashes.Text.fromInt(rounds(1000)(0)) + " " + Ashes.Text.fromInt(sumAll(gathered(100000)(fresh(2)([]))([]))(0)))
