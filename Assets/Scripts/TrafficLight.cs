using UnityEngine;

// Stanje jedne glave semafora.
public enum TrafficLightState { Red, Yellow, Green }

// Jedna glava semafora - upravlja time koja je od 3 "lampice" (kugle) trenutno vidljiva.
public class TrafficLight : MonoBehaviour
{
    public GameObject redLamp;
    public GameObject yellowLamp;
    public GameObject greenLamp;

    public void SetState(TrafficLightState state)
    {
        if (redLamp != null) redLamp.SetActive(state == TrafficLightState.Red);
        if (yellowLamp != null) yellowLamp.SetActive(state == TrafficLightState.Yellow);
        if (greenLamp != null) greenLamp.SetActive(state == TrafficLightState.Green);
    }
}
