// expect: 34 68 24 75 47 1:7/2 100130000 1000
// A function inside another one conses a counted result onto its list parameter (`inner(Leaf(x)) ::
// ts`), and a third function calls it as a capture, whose name says nothing of what it returns. The
// list is read there, returned to the next caller, taken apart by a match, built twice over, read
// after it was shared, answered on one branch only, and the state a loop builds and answers.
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

let recursive bump acc n =
    if n <= 0
    then acc
    else
        match acc with
            | Leaf(v) ->
                bump(Node(Leaf(v))(n))(n - 1)
            | Node(l, v) ->
                bump(Node(l)(v + 1))(n - 1)

let recursive burn n acc =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else burn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let all (k: Int) (rounds: Int) =
    (let onto x ts =
        let inner y = bump(y)(3 + k - k)
        in inner(Leaf(x)) :: ts
    in
        let read n =
            totals(onto(n)([Leaf(k)]))(0)
        in
            let twice n =
                [Leaf(k)]
                |> onto(n + k)
                |> onto(n)
            in
                let first n =
                    match onto(n)([]) with
                        | h :: _ -> value(h)
                        | [] -> 0
                in
                    let perhaps n ts =
                        if n % 2 == 0
                        then onto(n)(ts)
                        else ts
                    in
                        let recursive gathered i sum =
                            if i == 0
                            then sum
                            else
                                gathered(i - 1)(sum + totals(twice(i))(0))
                        in
                            let recursive built i ts =
                                if i == 0
                                then ts
                                else
                                    ts
                                    |> perhaps(i)
                                    |> built(i - 1)
                            in
                                let throughLet n =
                                    let ts = onto(n)([Leaf(n)])
                                    in
                                        let us = onto(n + 1)(ts)
                                        in totals(ts)(0) + Ashes.Collection.List.length(us)
                                in
                                    let pairOf n =
                                        match twice(n) with
                                            | a :: b :: _ ->
                                                Ashes.Text.fromInt(value(a) / 6) + ":" + Ashes.Text.fromInt(value(b))
                                            | _ -> ""
                                    in
                                        let sums =
                                            [read(1) + read(2) + read(3) + read(4), totals(twice(1))(0) + totals(twice(2))(0) + totals(twice(3))(0) + totals(twice(4))(0), first(1) + first(2) + first(3) + k + k + k, totals(built(6)([]))(0) + totals(built(7)([Leaf(20)]))(0) + k, throughLet(4) + throughLet(5) + throughLet(1) + k + k + k]
                                        in
                                            let texts =
                                                Ashes.Collection.List.map(given (s) -> Ashes.Text.fromInt(s))(sums)
                                            in
                                                Ashes.Text.join(" ")(texts) + " " + pairOf(1) + "/2 " + Ashes.Text.fromInt(gathered(rounds)(0)))

Ashes.IO.print(all(1)(10000) + " " + Ashes.Text.fromInt(burn(1000)([])))
