// expect: seed0:0/1000 seed1:1/1000 seed2:2/1000 seed3:3/1000 seed100000:100000/1000
// A successor let whose arena cell holds a tuple its own let bound (let t = (s, k + 1) in Full(t))
// is also the loop's result at the exit: the exit releases the tuple's elements as the back edge's
// copy does; 0, 1, 2, 3 and 100,000 iterations.
type Box(a) =
    | Empty
    | Full(a)
    | Two(a, a)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let show b =
    match b with
        | Empty -> "empty"
        | Full((s, k)) -> s + ":" + Ashes.Text.fromInt(k)
        | Two((s, k), (u, j)) -> s + u + ":" + Ashes.Text.fromInt(k + j)

let recursive loop n last =
    if n == 0
    then last
    else
        let next =
            match last with
                | Empty -> Empty
                | Full((s, k)) ->
                    let t = (s, k + 1)
                    in Full(t)
                | Two(_p, _q) -> Empty
        in
            if n == 1
            then next
            else loop(n - 1)(next)

let run k =
    (let r = loop(k)(Full(("seed" + Ashes.Text.fromInt(k), 0)))
    in
        let junk = churn(1000)([])
        in
            show(r) + "/" + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))

Ashes.IO.print(run(0) + " " + run(1) + " " + run(2) + " " + run(3) + " " + run(100000))
