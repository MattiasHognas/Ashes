// expect: 11490/55
// A list of a number and a list of numbers, made for a call, is released with its pairs although the call's
// result has the type of a pair's own list; a list the callee answers out of a pair stays readable.
type Tree(K, V) =
    | Empty
    | Node(Int, Tree(K, V), K, V, Tree(K, V))

let foldLeft folder state =
    (let recursive go acc map =
        match map with
            | Empty -> acc
            | Node(_height, left, key, value, right) ->
                let afterLeft = go(acc)(left)
                in
                    let afterNode = folder(afterLeft)(key)(value)
                    in go(afterNode)(right)
    in go(state))

let toList map =
    (let prepend rest key value = (key, value) :: rest
    in foldLeft(prepend)([])(map))

let single k v = Node(1)(Empty)(k)(v)(Empty)

let recursive has (sources: List(Int)) (v: Int) =
    match sources with
        | [] -> false
        | s :: rest ->
            if s == v
            then true
            else has(rest)(v)

let recursive storing (stores: List((Int, List(Int)))) (v: Int) (slots: List(Int)) =
    match stores with
        | [] -> slots
        | (slot, sources) :: rest ->
            if has(sources)(v)
            then storing(rest)(v)(slot :: slots)
            else storing(rest)(v)(slots)

let reaching (n: Int) =
    storing(Empty
    |> Node(2)(single(1)([2]))(n)([1, 3])
    |> toList)(3)([n])

let recursive build (n: Int) (k: Int) (acc: List((Int, List(Int)))) =
    if n == 0
    then acc
    else build(n - 1)(k)((n + k, [n + k, n + 1, k]) :: acc)

let recursive sum (xs: List(Int)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: r -> sum(r)(acc * 3 + x)

let recursive pick (stores: List((Int, List(Int)))) (v: Int) (slots: List(Int)) =
    match stores with
        | [] -> slots
        | (slot, sources) :: rest ->
            if slot == v
            then sources
            else pick(rest)(v)(slots)

let recursive tailOf (stores: List((Int, List(Int)))) (v: Int) =
    match stores with
        | [] -> [v]
        | (slot, _ :: more) :: rest ->
            if slot == v
            then more
            else tailOf(rest)(v)
        | _ :: rest -> tailOf(rest)(v)

let recursive onto (stores: List((Int, List(Int)))) (v: Int) (slots: List(Int)) =
    match stores with
        | [] -> slots
        | (slot, sources) :: rest ->
            if slot == v
            then slot :: sources
            else onto(rest)(v)(slot :: slots)

let recursive keepLast (stores: List((Int, List(Int)))) (best: List(Int)) =
    match stores with
        | [] -> best
        | (_, sources) :: rest -> keepLast(rest)(sources)

let firstOf (stores: List((Int, List(Int)))) =
    match stores with
        | (_, sources) :: _ -> sources
        | [] -> []

let applied f (n: Int) =
    []
    |> build(2)(n)
    |> f

let recursive loop (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        let picked =
            pick(build(3)(n)([]))(n + 2)([n])
        in
            let tail =
                tailOf(build(3)(n)([]))(n + 2)
            in
                let front =
                    onto(build(3)(n)([]))(n + 3)([n])
                in
                    let last =
                        keepLast(build(3)(n)([]))([n])
                    in
                        let first =
                            []
                            |> build(3)(n)
                            |> firstOf
                        in
                            let through = applied(firstOf)(n)
                            in loop(n - 1)(acc + sum(picked)(0) + sum(tail)(1) + sum(front)(2) + sum(last)(3) + sum(first)(4) + sum(through)(5))

let recursive reached (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        match reaching(n) with
            | a :: _ -> reached(n - 1)(acc + a)
            | [] -> reached(n - 1)(acc)

Ashes.IO.print(Ashes.Text.fromInt(loop(10)(0)) + "/" + Ashes.Text.fromInt(reached(10)(0)))
