// expect: t900 | t0. | t0. | t2. | t2. | t4. | t8. t104. t102. t100. t900 | 1069
// Two functions calling each other in tail position: one binds, by a let, a match whose first arm
// concatenates onto an element of a fresh list and whose other arm is the state, and hands the let
// on as the next state; in a second group the old state is consed onto an accumulator too. 0, 1, 2,
// 3, 4, 5 and 9 rounds, then 200 more walks.
let mk i = "t" + Ashes.Text.fromInt(i)

let mks i =
    if i % 4 == 3
    then []
    else [mk(i), mk(i + 100)]

let recursive ping i n st =
    if i == n
    then st
    else
        let a =
            match mks(i) with
                | x :: _ -> x + "."
                | _ -> st
        in pong(i + 1)(n)(a)
and pong i n st =
    if i == n
    then st
    else ping(i + 1)(n)(st)

let walk n =
    900
    |> mk
    |> ping(0)(n)

let recursive left i n st acc =
    if i == n
    then st :: acc
    else
        let a =
            match mks(i) with
                | _ :: x :: _ -> x + "."
                | _ -> st
        in
            let b = a
            in right(i + 1)(n)(b)(st :: acc)
and right i n st acc =
    if i == n
    then st :: acc
    else left(i + 1)(n)(st)(acc)

let trail n =
    left(0)(n)(mk(900))([])

let recursive rounds i acc =
    if i == 200
    then acc
    else
        rounds(i + 1)(acc + Ashes.Text.byteLength(walk(i % 7)) + Ashes.Collection.List.length(trail(i % 5)))

Ashes.IO.print(walk(0) + " | " + walk(1) + " | " + walk(2) + " | " + walk(3) + " | " + walk(4) + " | " + walk(5) + " | " + walk(9) + " " + Ashes.Text.join(" ")(trail(5)) + " | " + Ashes.Text.fromInt(rounds(0)(0)))
