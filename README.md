# VIRUS — Personal AI Agent & Distributed Intelligence System

> Building an intelligent, reliable, and always-available AI system that simplifies everyday life.

## Overview

VIRUS is an experimental personal AI agent designed to extend beyond traditional conversational AI. Its purpose is to understand context, automate tasks, interact with external systems, and assist with real-world activities.

The project focuses on building an efficient AI middleware layer capable of orchestrating multiple AI models, tools, services, and geographically distributed virtual machines through a unified architecture.

## Current implementation and deployment

The current local code contains a .NET 10 gateway, a separate .NET MCP tool host, and a demo agent task loop. See the [middleware guide](middleware/README.md) for the implemented API. The [CI/CD guide](middleware/deploy/README.md) maps the Ubuntu gateway release, staging setup, and automatic rollback/rebuild process. The workflows are not active on a VM until their GitHub variables, Tailscale identity, and VM service files are configured. The database code is still SQLite; PostgreSQL and live model/speech integration remain production work.

## Vision

To build a persistent personal AI assistant that can understand its user's needs, adapt over time, and assist with everyday personal and professional activities with minimal manual intervention.

## Core Objectives

- **Personal Intelligence:** Context awareness, persistent memory, reasoning, and personalized assistance.
- **Real-World Automation:** Execute tasks, manage workflows, and interact with external applications.
- **Distributed Infrastructure:** Connect and coordinate multiple virtual machines.
- **High Availability:** Maintain service availability through redundancy, failover, and fault-tolerant infrastructure.
- **Intelligent Middleware:** Centralized orchestration of AI models, tools, services, and computational resources.
- **Model Independence:** Support multiple local and cloud-based AI models without dependency on a single provider.
- **Resource Efficiency:** Optimize computational resources, latency, and operational costs.
- **Privacy & Security:** Maintain controlled access to personal information and infrastructure.

## Proposed System Architecture

```text
                User Interfaces
                       |
                 API Gateway
                       |
              VIRUS Middleware
                       |
       +---------------+---------------+
       |               |               |
   AI Engine      Task Engine     Memory Engine
       |               |               |
   AI Models      Tool / MCP       Data Stores
                  Integrations
                       |
           Infrastructure Orchestrator
                       |
        +--------------+--------------+
        |              |              |
       VM 01          VM 02          VM 03
        |              |              |
        +--------------+--------------+
                       |
          Monitoring & Health Checks
```

## Planned Capabilities

- Long-term and short-term memory
- Intelligent model routing
- Autonomous task execution with human approval
- Multi-agent communication
- Voice-based interaction
- Scheduled and event-driven workflows
- Personal knowledge management
- External API and MCP integrations
- Distributed workload execution
- Automatic failover and service recovery
- Centralized logging and infrastructure monitoring

## Engineering Principles

- Modular and loosely coupled architecture
- Scalability without unnecessary complexity
- Reliability over feature quantity
- Security and privacy by design
- Observability across distributed services
- Graceful degradation during infrastructure failures
- Human oversight for sensitive operations

## Development Roadmap

- [ ] Core middleware architecture
- [ ] Multi-VM connectivity and management
- [ ] AI model integration and routing
- [ ] Tool execution and MCP integration
- [ ] Persistent memory system
- [ ] Distributed task scheduling
- [ ] Health monitoring and load balancing
- [ ] High-availability and failover mechanisms
- [ ] Voice and multimodal interaction
- [ ] Proactive personal assistance

## Project Status

**Experimental — Under Active Development**

VIRUS is an ongoing engineering and research initiative exploring personal AI, intelligent automation, distributed systems, and reliable infrastructure.

## License

Licensed under the Apache License 2.0.

---

**The ultimate goal is not to build another chatbot, but to build an AI system capable of becoming a reliable part of everyday life.**
