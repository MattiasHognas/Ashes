// expect: t5,t3,t1,t900,t901,t902|t3,t1,t900,t901,t902|t3,t1,t900,t901,t902|t1,t900,t901,t902|t1,t900,t901,t902|t900,t901,t902#t7,t5,t3,t1,t900,t901,t902|t7,t5,t3,t1,t900,t901,t902|t5,t3,t1,t900,t901,t902|t5,t3,t1,t900,t901,t902|t3,t1,t900,t901,t902|t3,t1,t900,t901,t902|t1,t900,t901,t902|t1,t900,t901,t902|t900,t901,t902#t900,t901,t902
let tx i = "t" + Ashes.Text.fromInt(i)

let ls i =
    if i % 4 == 3
    then []
    else [tx(i), tx(i + 1), tx(i + 2)]

let show v = Ashes.Text.join(",")(v)

let recursive ping i n st acc =
    if i == n
    then st :: acc
    else
        match ls(i) with
            | _ :: js ->
                let a =
                    match js with
                        | h :: _ -> h :: st
                        | [] -> st
                in pong(i + 1)(n)(a)(st :: acc)
            | [] -> pong(i + 1)(n)(st)(st :: acc)
and pong i n st acc =
    if i == n
    then st :: acc
    else ping(i + 1)(n)(st)(st :: acc)

let run n =
    []
    |> ping(0)(n)(ls(900))
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join("|")

Ashes.IO.print(run(5) + "#" + run(8) + "#" + run(0))
